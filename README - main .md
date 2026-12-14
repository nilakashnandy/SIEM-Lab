# Payroll Lab | Windows security monitoring with Splunk

I built a small Windows security monitoring lab around a demo payroll app. I used Sysmon to record when the app started, Windows Application logs to record its sign-in results, and Splunk to bring those events together in one dashboard.

In the end-to-end test, I launched Payroll Lab once, tried one wrong PIN and one right PIN, and watched all three dashboard counters increase by one. The three new rows shared a process ID (PID), linking both sign-ins to that launch.

## How I approached the project

- **Give myself repeatable activity.** A C# Windows Forms app with a demo PIN lets me generate a success and a failure on demand. It logs the outcome and the process ID.
- **Use the source that can answer each question.** Sysmon can show when an executable starts. The payroll app knows whether its own sign-in succeeded. I kept both signals so I could link the actions in Splunk.
- **Verify each stage.** I checked Windows Event Viewer first, searched the Splunk index for raw events next, and built the visual panels once those searches returned the expected results.
- **Turn the logs into a detection.** I added dashboard logic to flag repeated after-hours failures and defined a scheduled alert for the same threshold.

```text
PayrollLab.exe launch -> Sysmon Operational log (1) ---------+
Wrong or right PIN --> Windows Application log (1002/1001) --+
                                                             v
                         Universal Forwarder -> TCP 9997 -> Splunk Enterprise
                                                             v
                                              payroll_lab -> Classic Dashboard
```

The app, Sysmon, and the Universal Forwarder ran on my Windows desktop. Splunk Enterprise ran in a Linux container on the same PC through Docker Desktop. I used the browser on that PC to access Splunk.

## Project files

| File | Role |
|---|---|
| [PayrollLab.cs](PayrollLab.cs) | C# sign-in screen and Windows event writer |
| [sysmon-payroll.xml](sysmon-payroll.xml) | Process creation rule for the payroll executable |
| [inputs.conf](splunk-inputs/payroll_lab_inputs/local/inputs.conf) | Windows log channels, event filters, and the destination index |
| [payroll-dashboard.xml](payroll-dashboard.xml) | Classic dashboard written in Splunk Simple XML |

## 1. Generate and verify the Windows events

I installed [Microsoft Sysmon](https://learn.microsoft.com/en-us/sysinternals/downloads/sysmon) on Windows. In the commands below, run elevated Windows PowerShell from the project folder and replace the installer path with your own.

```powershell
$sysmon = 'C:\path\to\Sysmon64.exe'
& $sysmon -accepteula -i
```

I registered an Application log source, compiled the C# program, and put it at a fixed path so the Sysmon rule could match the executable.

```powershell
if (-not [System.Diagnostics.EventLog]::SourceExists('PayrollLab')) {
    New-EventLog -LogName Application -Source PayrollLab
}
New-Item -ItemType Directory -Path C:\PayrollLab -Force | Out-Null
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /out:C:\PayrollLab\PayrollLab.exe .\PayrollLab.cs
& $sysmon -c (Resolve-Path .\sysmon-payroll.xml).Path
Start-Process C:\PayrollLab\PayrollLab.exe
```

| My test action | Windows log | Event ID |
|---|---|---:|
| Open Payroll Lab | `Microsoft-Windows-Sysmon/Operational` | 1 |
| Sign in with the demo PIN `2468` | `Application`, provider `PayrollLab` | 1001 |
| Sign in with the wrong PIN `0000` | `Application`, provider `PayrollLab` | 1002 |

The sign-in entries contain `PayrollLabAuth actor=payroll.demo pid=<process ID>`. The PIN is only used in the demo app's comparison. The event message records the demo account and PID. I checked both channels in Event Viewer and used PowerShell to confirm the IDs.

```powershell
Get-WinEvent -FilterHashtable @{LogName='Application'; Id=1001,1002; StartTime=(Get-Date).AddMinutes(-10)} |
    Where-Object ProviderName -eq 'PayrollLab' |
    Select-Object TimeCreated, Id

Get-WinEvent -FilterHashtable @{LogName='Microsoft-Windows-Sysmon/Operational'; Id=1; StartTime=(Get-Date).AddMinutes(-10)} |
    Where-Object { $_.ToXml() -like '*C:\PayrollLab\PayrollLab.exe</Data>*' } |
    Select-Object TimeCreated, Id
```

## 2. Run Splunk and forward the matching events

I installed Docker Desktop with the WSL 2 backend and enabled **Settings → Resources → Network → Enable host networking**. I ran Splunk Enterprise with the official container image and used named volumes for its configuration and data. Docker's host networking made Splunk reachable from Windows on the same PC. Run the following if you accept the [Splunk General Terms](https://www.splunk.com/en_us/legal/splunk-general-terms.html). Enter your own Splunk admin password when prompted.

```powershell
$env:SPLUNK_PASSWORD = [System.Net.NetworkCredential]::new('', (Read-Host 'Splunk admin password' -AsSecureString)).Password
docker run -d --name payroll-splunk-fixed --network host `
    -v payroll-splunk-config:/opt/splunk/etc `
    -v payroll-splunk-data:/opt/splunk/var `
    -e SPLUNK_PASSWORD -e 'SPLUNK_START_ARGS=--accept-license' `
    -e 'SPLUNK_GENERAL_TERMS=--accept-sgt-current-at-splunk-com' splunk/splunk:latest
Remove-Item Env:\SPLUNK_PASSWORD
```

I opened `http://127.0.0.1:8000` on Windows and signed in as `admin`.

1. **Settings → Indexes → New Index.** I created an **Events** index named `payroll_lab`.
2. **Settings → Forwarding and receiving → Configure receiving.** I enabled TCP port `9997`.
3. On Windows, I ran the 64-bit Universal Forwarder installer, selected **Splunk Enterprise**, left the deployment server blank, and entered `127.0.0.1` and `9997` as the receiving address and port. I left the optional log inputs unselected and supplied the lab's filters below.

In elevated Windows PowerShell, I gave the forwarder service account permission to read event logs and installed the input configuration. The filters send only the matching payroll events into `payroll_lab`.

```powershell
Add-LocalGroupMember -Group 'Event Log Readers' -Member 'NT SERVICE\SplunkForwarder'

$source = '.\splunk-inputs\payroll_lab_inputs'
$destination = "$env:ProgramFiles\SplunkUniversalForwarder\etc\apps"
Copy-Item -LiteralPath $source -Destination $destination -Recurse -Force
Restart-Service -Name SplunkForwarder
Get-Service -Name SplunkForwarder
```

## 3. Check what arrived and build the dashboard

After starting the app and trying both PINs, I ran this search in **Search & Reporting**. `rex` extracts the event ID from the Windows XML and `table` shows the timestamp, source, and ID.

```spl
index=payroll_lab earliest=-5m
| rex "<EventID(?:[[:space:]][^>]*)?>(?<event_id>[0-9]+)</EventID>"
| table _time source event_id
| sort - _time
```

I confirmed that Splunk received **1**, **1001**, and **1002**. Then I created a **Classic Dashboard** named **Payroll Lab Monitoring**, opened **Edit → Source**, replaced the source with [payroll-dashboard.xml](payroll-dashboard.xml), and saved it.

- A shared search extracts the provider, event ID, account, and PID. It labels each event as a process start, accepted sign-in, or rejected sign-in.
- Three counters show how many events of each kind occurred. The time chart shows when the activity happened, and the recent activity table shows the host, account, PID, and event details.
- For the final check, I noted the current counts, opened the app once, and entered `0000` and `2468` once each. All three counters increased by **one**, and the new rows shared the same **PID**.

## 4. After-hours detection

The dashboard source also includes an **Overnight sign-in alert** panel. It counts event **1002** by host, account, and overnight window. At **five failures** from **11 p.m. to 6 a.m. IST**, it flags the threshold in the table. A saved Splunk alert can record the matching result under **Activity → Triggered Alerts**.

```spl
index=payroll_lab earliest=-8h latest=now "PayrollLabAuth"
| rex "<EventID(?:[[:space:]][^>]*)?>(?<event_id>[0-9]+)</EventID>"
| rex "PayrollLabAuth actor=(?<account>[A-Za-z0-9._-]+)"
| where event_id="1002"
| eval ist_hour=floor((_time+19800)/3600)%24, night=floor((_time+19800-82800)/86400)
| where ist_hour=23 OR ist_hour<6
| stats count AS failed_attempts BY host account night
| where failed_attempts>=5
```

In **Save As → Alert**, use a scheduled search with cron `*/5 * * * *`, a range of **-8h to now**, and the trigger **Number of Results is greater than 0**. Select **For each result**, throttle for **24 hours** by `host,account,night`, and select **Add to Triggered Alerts**. The core dashboard test was verified live. The scheduled alert's live overnight trigger remains to be verified.

## References

- [Microsoft Sysinternals Sysmon](https://learn.microsoft.com/en-us/sysinternals/downloads/sysmon)
- [Docker Desktop host networking](https://docs.docker.com/engine/network/drivers/host/#docker-desktop) and [Splunk's Docker setup](https://splunk.github.io/docker-splunk/SETUP.html)
- [Splunk's Windows Universal Forwarder setup](https://help.splunk.com/en/data-management/forward-data/universal-forwarder-manual/10.6/install-the-universal-forwarder/install-a-windows-universal-forwarder)
- [Splunk Simple XML dashboard editing](https://help.splunk.com/en/splunk-enterprise/create-dashboards-and-reports/simple-xml-dashboards/10.0/create-dashboards-with-simple-xml/editing-simple-xml)
- [Splunk scheduled alerts](https://help.splunk.com/en/splunk-enterprise/alert-and-respond/alerting-manual/10.4/create-alerts/create-scheduled-alerts)

<!-- Add tutorial video titles and links here if you used any. The project notes record the documentation above. -->

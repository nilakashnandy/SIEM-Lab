# Payroll Lab | Windows security monitoring with Splunk

I built a Windows SEIM on a demo payroll app. I used Sysmon to record events - App start, successful login and unsuccessful login. And Splunk to collect events together in classic dashboard.

In the demo I launched Payroll Lab and tried wrong and right PINs and recorded the updates dashboard. The rows shared a process ID that links both signins.

## How I approached the project

- **Make a repeatable test activity.** A basic C# Win forms app with a demo PIN lets me create a success or failure login. It logs the action & process ID.
- **Log the info from respective tool.** Sysmon tells me when an app launches and the payroll app knows if the login worked. I kept both logs so I can connect everything in Splunk.
- **Check each stage.** I checked Windows Event Viewer first, searched the Splunk index for raw events and built the dashboard once everything matched up.
- **Turn the logs into alerts.** I set up dashboard logic to flag repeated after hours failures and made a scheduled alert for the same time frame.

## Demo 1 – Application & Authentication Monitoring
I launch Payroll Lab and try one incorrect PIN and one correct PIN. Splunk records the launch and both signn in outcomes. All three events share the same process ID, linking them to the same app session.

https://github.com/user-attachments/assets/d0783090-6b33-48aa-b807-f6f38b76a2ed

<br><br>


## Demo 2 – After hours Brute Force Detection
I simulate a brute force attempt by entering five incorrect PINs during after hours. Splunk flags five or more failed sign-ins for the same account and device within the 11 p.m. to 6 a.m. IST window.

https://github.com/user-attachments/assets/c25f6c0a-ff9b-4ac5-b18c-21782be9a922

<br><br>

## Detection Logic
```tex
                    PayrollLab.exe
                          |
              +-----------+-----------+
              |                       |
       Application Log          Sysmon Operational
       Event ID 1001/1002       Event ID 1
              |                       |
              +-----------+-----------+
                          |
                 Universal Forwarder
                          |
                      TCP 9997
                          |
                  Splunk Enterprise
                          |
                     payroll_lab
                          |
                  Classic Dashboard
                          |
              +-----------+-----------+
              |                       |
         VIDEO 1                  VIDEO 2
     Login Event Monitoring    Brute-Force Detection
              |                       |
       Launch Event ID          5≥ Failed PIN Attempts
       Successful Login         After Office Hours
       Failed Login Event              |
                               Splunk Alert Triggered
```

The app, Sysmon and Universal forwarder ran on my Windows desktop.
Splunk Enterprise ran in Linux container through Docker Desktop.
I used browser on PC to access Splunk.

## Project files

| File | Role |
|---|---|
| [PayrollLab.cs](PayrollLab.cs) | C# sign-in screen and Windows event writer |
| [sysmon-payroll.xml](sysmon-payroll.xml) | Process creation rule for the payroll executable |
| [inputs.conf](splunk-inputs/payroll_lab_inputs/local/inputs.conf) | Windows log channels, event filters, and the destination index |
| [payroll-dashboard.xml](payroll-dashboard.xml) | Classic dashboard written in Splunk Simple XML |

## 1. Generate and verify the Windows events

I installed Microsoft Sysmon on Windows. In the commands below I ran Windows PowerShell from the project folder and replaced the installer path with your own.

```powershell
$sysmon = 'C:\Users\<username>\Downloads\SysinternalsSuite\Sysmon.exe'
& $sysmon -accepteula -i
```

I registered the Application log source, compiled the C# program and put the exe in a fixed folder so  Sysmon rule could match it.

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

I installed Docker Desktop with the WSL 2 backend and enabled **Settings → Resources → Network → Enable host networking**. I ran Splunk Enterprise with the official container image and used named volumes for its configuration and data. Docker's host networking made Splunk reachable from Windows on the same PC.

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
3. On Windows, I ran the Universal Forwarder, selected **Splunk Enterprise**, left the deployment server blank, and entered `127.0.0.1` and `9997` as the receiving address and port. I left the optional log inputs unselected and supplied the lab's filters below.

In Windows PowerShell, I gave the forwarder service account permission to read event logs and installed the input configuration. The filters send only the matching payroll events into `payroll_lab`.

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

## 4. After hours detection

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


## References & Ai Tools

- Microsoft Sysinternals Sysmon
- Docker Desktop host networking and Splunk's Docker setup
- Splunk's Windows Universal Forwarder setup
- Splunk Simple XML dashboard editing
- Splunk scheduled alerts
- Local LLM - Huihui-Qwen3.5-9B-abliterated-GGUF (Runtime - LM Studio)
- Cloud Ai - ChatGPT Sol-6.1 (Runtime - Web Browser)



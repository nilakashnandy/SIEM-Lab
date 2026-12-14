using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

internal static class PayrollLab
{
    private const string EventSource = "PayrollLab";
    private const string DemoUser = "payroll.demo";
    private const string DemoPin = "2468";
    private static readonly string[] DemoAccounts =
    {
        DemoUser, "payroll.analyst", "payroll.manager", "payroll.auditor"
    };

    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        using (Process process = Process.GetCurrentProcess())
        using (Form window = CreateWindow(process.Id))
        {
            Application.Run(window);
        }
    }

    private static Form CreateWindow(int processId)
    {
        Color background = Color.FromArgb(237, 242, 248);
        Color ink = Color.FromArgb(22, 35, 60);
        Color muted = Color.FromArgb(74, 89, 112);
        Color fieldBackground = Color.FromArgb(241, 245, 250);
        Color accent = Color.FromArgb(41, 77, 190);
        Color acceptedColor = Color.FromArgb(18, 103, 67);
        Color rejectedColor = Color.FromArgb(160, 42, 48);
        var bodyFont = new Font("Segoe UI", 11F);
        var labelFont = new Font("Segoe UI", 10F, FontStyle.Bold);
        var titleFont = new Font("Segoe UI", 27F, FontStyle.Bold);

        var window = new Form
        {
            Text = "Payroll Lab",
            StartPosition = FormStartPosition.CenterScreen,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            BackColor = background,
            ClientSize = new Size(460, 472),
            AutoScaleDimensions = new SizeF(96F, 96F),
            AutoScaleMode = AutoScaleMode.Dpi
        };
        var card = new Panel
        {
            BackColor = background,
            Bounds = new Rectangle(24, 20, 412, 432)
        };
        card.Paint += PaintCard;

        var account = new ComboBox
        {
            AccessibleName = "Demo account",
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            BackColor = fieldBackground,
            ForeColor = ink,
            Font = bodyFont,
            Location = new Point(32, 181),
            Width = 348,
            TabIndex = 0
        };
        account.Items.AddRange(DemoAccounts);
        account.SelectedIndex = 0;

        var pinField = new Panel
        {
            BackColor = fieldBackground,
            Bounds = new Rectangle(32, 262, 348, 43),
            TabIndex = 1
        };
        var pin = new TextBox
        {
            AccessibleName = "Demo PIN",
            UseSystemPasswordChar = true,
            MaxLength = 12,
            BorderStyle = BorderStyle.None,
            BackColor = fieldBackground,
            ForeColor = ink,
            Font = bodyFont,
            Location = new Point(14, 11),
            Width = 320,
            TabIndex = 0
        };
        pinField.Controls.Add(pin);
        pinField.Click += delegate { pin.Focus(); };

        var submit = new Button
        {
            Text = "Sign in",
            Font = labelFont,
            BackColor = accent,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
            Bounds = new Rectangle(32, 326, 348, 46),
            TabIndex = 2
        };
        submit.FlatAppearance.BorderSize = 0;
        submit.FlatAppearance.MouseOverBackColor = Color.FromArgb(34, 62, 157);
        submit.FlatAppearance.MouseDownBackColor = Color.FromArgb(27, 49, 125);
        var status = CreateLabel(String.Empty, new Rectangle(32, 382, 348, 24), labelFont, muted);
        status.AccessibleName = "Sign-in status";
        account.SelectedIndexChanged += delegate
        {
            pin.Clear();
            status.Text = String.Empty;
        };

        submit.Click += delegate
        {
            string username = (string)account.SelectedItem;
            bool accepted = String.Equals(pin.Text, DemoPin, StringComparison.Ordinal);
            pin.Clear();

            try
            {
                WriteSignInEvent(processId, username, accepted);
                status.ForeColor = accepted ? acceptedColor : rejectedColor;
                status.Text = accepted ? "Demo sign-in accepted." : "Demo sign-in rejected.";
            }
            catch (Exception error)
            {
                status.ForeColor = rejectedColor;
                status.Text = "Could not write the sign-in event.";
                MessageBox.Show(window, error.Message, "Payroll Lab logging error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            pin.Focus();
        };

        card.Controls.Add(CreateLabel("PAYROLL LAB", new Rectangle(32, 27, 348, 23), labelFont, accent));
        card.Controls.Add(CreateLabel("Sign in", new Rectangle(32, 55, 348, 48), titleFont, ink));
        card.Controls.Add(CreateLabel("Choose a demo account and enter a PIN.", new Rectangle(32, 106, 348, 25), bodyFont, muted));
        card.Controls.Add(CreateLabel("Demo account", new Rectangle(32, 149, 348, 22), labelFont, ink));
        card.Controls.Add(account);
        card.Controls.Add(CreateLabel("Demo PIN", new Rectangle(32, 236, 348, 22), labelFont, ink));
        card.Controls.Add(pinField);
        card.Controls.Add(submit);
        card.Controls.Add(status);
        window.Controls.Add(card);
        window.AcceptButton = submit;
        window.Shown += delegate { pin.Focus(); };
        window.Disposed += delegate
        {
            bodyFont.Dispose();
            labelFont.Dispose();
            titleFont.Dispose();
        };
        return window;
    }

    private static Label CreateLabel(string text, Rectangle bounds, Font font, Color foreground)
    {
        return new Label
        {
            Text = text,
            Bounds = bounds,
            Font = font,
            ForeColor = foreground,
            BackColor = Color.White,
            TextAlign = ContentAlignment.MiddleLeft,
            UseMnemonic = false
        };
    }

    private static void PaintCard(object sender, PaintEventArgs e)
    {
        var card = (Panel)sender;
        int width = card.ClientSize.Width - 1;
        int height = card.ClientSize.Height - 1;
        int diameter = (int)Math.Round(36 * e.Graphics.DpiX / 96);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

        using (var outline = new GraphicsPath())
        using (var border = new Pen(Color.FromArgb(219, 227, 239)))
        {
            outline.AddArc(0, 0, diameter, diameter, 180, 90);
            outline.AddArc(width - diameter, 0, diameter, diameter, 270, 90);
            outline.AddArc(width - diameter, height - diameter, diameter, diameter, 0, 90);
            outline.AddArc(0, height - diameter, diameter, diameter, 90, 90);
            outline.CloseFigure();
            e.Graphics.FillPath(Brushes.White, outline);
            e.Graphics.DrawPath(border, outline);
        }
    }

    private static void WriteSignInEvent(int processId, string username, bool accepted)
    {
        string message = String.Format(CultureInfo.InvariantCulture,
            "PayrollLabAuth actor={0} pid={1}", username, processId);
        EventLogEntryType entryType = accepted ? EventLogEntryType.Information : EventLogEntryType.Warning;
        int eventId = accepted ? 1001 : 1002;

        using (var eventLog = new EventLog("Application", ".", EventSource))
        {
            eventLog.WriteEntry(message, entryType, eventId);
        }
    }
}

namespace DoubaoAudio;

internal sealed class SettingsForm : Form
{
    internal TextBox KeyInput { get; }
    internal Button SaveButton { get; }
    internal Button RemoveButton { get; }
    internal Button CloseButton { get; }
    internal Button LoginButton { get; }
    internal Button ContinueButton { get; }
    internal TextBox LoginStatus { get; }
    internal bool ResumeRequested { get; private set; }
    internal Task? LoginTask { get; private set; }
    private CancellationTokenSource? loginCancellation;
    private bool closeAfterLogin;

    internal SettingsForm(KeyStore keys, SpeechRunner? runner = null, bool requireLogin = false)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(560, keys.IsSpeech ? 280 : 400);
        Text = keys.IsSpeech ? "豆包音频 1.0 设置" : "豆包音频 1.5 设置";
        AccessibleName = Text;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1,
            RowCount = 7, TabStop = false
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label
        {
            Text = $"填写{keys.KeyLabel}。仅在本机加密保存，保存时不联网。",
            Dock = DockStyle.Fill, AutoSize = true, TabStop = false,
            Margin = new Padding(3, 3, 3, 12)
        }, 0, 0);
        layout.Controls.Add(new Label
        {
            Text = keys.KeyLabel + "(&K)", AutoSize = true, TabStop = false, TabIndex = 0
        }, 0, 1);
        KeyInput = new TextBox
        {
            AccessibleName = keys.KeyLabel, UseSystemPasswordChar = true, MaxLength = 4096,
            Dock = DockStyle.Fill, TabIndex = 1
        };
        layout.Controls.Add(KeyInput, 0, 2);
        layout.Controls.Add(new Label
        {
            Text = keys.Exists ? "本机已保存，服务端权限未验证。填写新密钥可替换。"
                : keys.IsSpeech ? "尚未保存 1.0 语音接口使用的密钥。" : "尚未保存 1.5 方舟接口使用的密钥。",
            Dock = DockStyle.Fill, AutoSize = true, TabStop = false, Margin = new Padding(3, 12, 3, 12)
        }, 0, 3);
        LoginStatus = new TextBox
        {
            AccessibleName = "登录状态", ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill, TabIndex = 3,
            Text = requireLogin ? "火山引擎未登录或登录已过期。请登录后按“继续任务”。已有音频和次数已保留。"
                : "本地参考音频无需云账号登录。上传本地参考视频需要登录火山引擎；点击登录后请在官方网页完成授权。"
        };
        layout.Controls.Add(LoginStatus, 0, 4);
        LoginButton = MakeButton("登录火山引擎(&L)", "登录火山引擎", 4);
        LoginStatus.Visible = LoginButton.Visible = !keys.IsSpeech;
        LoginButton.Anchor = AnchorStyles.Left;
        layout.Controls.Add(LoginButton, 0, 5);
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, TabStop = false, TabIndex = 5 };
        SaveButton = MakeButton("保存(&S)", "保存", 0);
        RemoveButton = MakeButton("移除密钥(&R)", "移除密钥", 1);
        ContinueButton = MakeButton("继续任务(&T)", "继续任务", 2);
        ContinueButton.Visible = requireLogin;
        ContinueButton.Enabled = false;
        CloseButton = MakeButton("关闭(&C)", "关闭", 3);
        SaveButton.Enabled = false;
        RemoveButton.Enabled = keys.Exists;
        CloseButton.DialogResult = DialogResult.Cancel;
        buttons.Controls.AddRange([SaveButton, RemoveButton, ContinueButton, CloseButton]);
        layout.Controls.Add(buttons, 0, 6);
        Controls.Add(layout);
        AcceptButton = SaveButton;
        CancelButton = CloseButton;
        CloseButton.Click += (_, _) => Close();
        KeyInput.TextChanged += (_, _) => SaveButton.Enabled = KeyStore.IsValid(KeyInput.Text.Trim());
        SaveButton.Click += (_, _) =>
        {
            try
            {
                keys.Save(KeyInput.Text);
                KeyInput.Clear();
                MessageBox.Show(this, "密钥已在本机加密保存。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                RemoveButton.Enabled = true;
                if (!requireLogin) { DialogResult = DialogResult.OK; Close(); }
            }
            catch (Exception)
            {
                MessageBox.Show(this, "保存失败，请检查输入和本机文件权限。", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                KeyInput.Focus();
            }
        };
        RemoveButton.Click += (_, _) =>
        {
            if (MessageBox.Show(this, $"移除本机保存的{keys.KeyLabel}？这不会撤销云端密钥。", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try
            {
                keys.Delete();
                KeyInput.Clear();
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception)
            {
                MessageBox.Show(this, "移除失败，请检查本机文件权限。", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };
        LoginButton.Click += (_, _) =>
        {
            if (loginCancellation is not null) { loginCancellation.Cancel(); return; }
            LoginTask = LoginAsync();
        };
        ContinueButton.Click += (_, _) => { ResumeRequested = true; Close(); };
        Shown += (_, _) => { if (requireLogin) LoginStatus.Focus(); else KeyInput.Focus(); };
        FormClosing += (_, e) =>
        {
            if (loginCancellation is null) return;
            e.Cancel = true;
            closeAfterLogin = true;
            loginCancellation.Cancel();
            SetLoginStatus("正在取消登录并关闭窗口。");
        };
        FormClosed += (_, _) => { loginCancellation?.Cancel(); KeyInput.Clear(); };
        ResumeLayout(true);

        async Task LoginAsync()
        {
            using var source = new CancellationTokenSource();
            loginCancellation = source;
            LoginButton.Text = "取消登录(&L)";
            LoginButton.AccessibleName = "取消登录";
            ContinueButton.Enabled = false;
            KeyInput.Enabled = SaveButton.Enabled = RemoveButton.Enabled = false;
            SetLoginStatus("正在打开官方授权页面，请在浏览器中完成登录。可按“取消登录”停止等待。");
            try
            {
                await new MediaLogin(runner ?? SpeechRunner.Installed).SignIn(source.Token);
                if (!IsDisposed && !source.IsCancellationRequested)
                {
                    SetLoginStatus(requireLogin ? "登录完成。请按“继续任务”返回原任务。" : "登录完成，可以上传本地参考视频。");
                    ContinueButton.Enabled = true;
                }
            }
            catch (OperationCanceledException) { if (!IsDisposed) SetLoginStatus("已停止等待登录。若已在网页完成授权，官方登录状态仍以实际结果为准。"); }
            catch (AppError ex) { if (!IsDisposed) SetLoginStatus(ex.Message); }
            catch (Exception) { if (!IsDisposed) SetLoginStatus("无法完成登录，请检查网络和官方执行器后重试。"); }
            finally
            {
                loginCancellation = null;
                if (!IsDisposed)
                {
                    LoginButton.Text = "登录火山引擎(&L)";
                    LoginButton.AccessibleName = "登录火山引擎";
                    KeyInput.Enabled = true;
                    SaveButton.Enabled = KeyStore.IsValid(KeyInput.Text.Trim());
                    RemoveButton.Enabled = keys.Exists;
                    if (closeAfterLogin) Close();
                }
            }
        }
    }

    private void SetLoginStatus(string message)
    {
        LoginStatus.Text = message;
        if (LoginStatus.IsHandleCreated)
            LoginStatus.AccessibilityObject.RaiseAutomationNotification(System.Windows.Forms.Automation.AutomationNotificationKind.ActionCompleted,
                System.Windows.Forms.Automation.AutomationNotificationProcessing.ImportantMostRecent, message);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) loginCancellation?.Cancel();
        base.Dispose(disposing);
    }

    private static Button MakeButton(string text, string name, int index) => new()
    {
        Text = text, AccessibleName = name, TabIndex = index,
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 3, 8, 3)
    };
}

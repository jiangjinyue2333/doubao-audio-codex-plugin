namespace DoubaoAudio;

internal sealed class SettingsForm : Form
{
    internal TextBox KeyInput { get; }
    internal Button SaveButton { get; }
    internal Button RemoveButton { get; }
    internal Button CloseButton { get; }

    internal SettingsForm(KeyStore keys)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(560, 244);
        Text = "豆包音频设置";
        AccessibleName = "豆包音频设置";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1,
            RowCount = 5, TabStop = false
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label
        {
            Text = "填写火山方舟 API 密钥。仅在本机加密保存，保存时不联网。",
            Dock = DockStyle.Fill, AutoSize = true, TabStop = false,
            Margin = new Padding(3, 3, 3, 12)
        }, 0, 0);
        layout.Controls.Add(new Label
        {
            Text = "方舟 API 密钥(&K)", AutoSize = true, TabStop = false, TabIndex = 0
        }, 0, 1);
        KeyInput = new TextBox
        {
            AccessibleName = "方舟 API 密钥", UseSystemPasswordChar = true, MaxLength = 4096,
            Dock = DockStyle.Fill, TabIndex = 1
        };
        layout.Controls.Add(KeyInput, 0, 2);
        layout.Controls.Add(new Label
        {
            Text = keys.Exists ? "已配置。填写新密钥可替换；原值不会显示。" : "尚未配置。生成音频将使用你的方舟账户额度。",
            Dock = DockStyle.Fill, AutoSize = true, TabStop = false, Margin = new Padding(3, 12, 3, 12)
        }, 0, 3);
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, TabStop = false, TabIndex = 2 };
        SaveButton = MakeButton("保存(&S)", "保存", 0);
        RemoveButton = MakeButton("移除密钥(&R)", "移除密钥", 1);
        CloseButton = MakeButton("关闭(&C)", "关闭", 2);
        SaveButton.Enabled = false;
        RemoveButton.Enabled = keys.Exists;
        CloseButton.DialogResult = DialogResult.Cancel;
        buttons.Controls.AddRange([SaveButton, RemoveButton, CloseButton]);
        layout.Controls.Add(buttons, 0, 4);
        Controls.Add(layout);
        AcceptButton = SaveButton;
        CancelButton = CloseButton;
        KeyInput.TextChanged += (_, _) => SaveButton.Enabled = KeyStore.IsValid(KeyInput.Text.Trim());
        SaveButton.Click += (_, _) =>
        {
            try
            {
                keys.Save(KeyInput.Text);
                KeyInput.Clear();
                MessageBox.Show(this, "密钥已在本机加密保存。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception)
            {
                MessageBox.Show(this, "保存失败，请检查输入和本机文件权限。", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                KeyInput.Focus();
            }
        };
        RemoveButton.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "移除本机保存的密钥？这不会撤销方舟云端密钥。", Text,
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
        Shown += (_, _) => KeyInput.Focus();
        FormClosed += (_, _) => KeyInput.Clear();
        ResumeLayout(true);
    }

    private static Button MakeButton(string text, string name, int index) => new()
    {
        Text = text, AccessibleName = name, TabIndex = index,
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 3, 8, 3)
    };
}

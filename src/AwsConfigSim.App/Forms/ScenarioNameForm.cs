namespace AwsConfigSim.App.Forms;

/// <summary>シナリオの名前と説明を入力する小さなダイアログ。</summary>
public sealed class ScenarioNameForm : Form
{
    private readonly TextBox _txtName = new();
    private readonly TextBox _txtDescription = new();

    public ScenarioNameForm(string suggestedName, string? description)
    {
        Text = "シナリオの保存";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ClientSize = new Size(560, 230);
        Font = new Font("Yu Gothic UI", 9F);

        var lblName = new Label { Text = "名前", AutoSize = true, Location = new Point(16, 20) };
        _txtName.Location = new Point(16, 40);
        _txtName.Width = 520;
        _txtName.Text = suggestedName;

        var lblDesc = new Label { Text = "説明 (任意)", AutoSize = true, Location = new Point(16, 76) };
        _txtDescription.Location = new Point(16, 96);
        _txtDescription.Width = 520;
        _txtDescription.Height = 60;
        _txtDescription.Multiline = true;
        _txtDescription.ScrollBars = ScrollBars.Vertical;
        _txtDescription.Text = description ?? string.Empty;

        var ok = new Button { Text = "保存(&S)", Width = 110, Height = 30, Location = new Point(316, 172) };
        ok.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_txtName.Text))
            {
                MessageBox.Show(this, "名前を入力してください。", "シナリオの保存",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        };

        var cancel = new Button
        {
            Text = "キャンセル(&C)",
            Width = 110,
            Height = 30,
            Location = new Point(436, 172),
            DialogResult = DialogResult.Cancel,
        };

        Controls.AddRange(new Control[] { lblName, _txtName, lblDesc, _txtDescription, ok, cancel });
        AcceptButton = ok;
        CancelButton = cancel;
    }

    public string ScenarioName => _txtName.Text.Trim();

    public string? Description =>
        string.IsNullOrWhiteSpace(_txtDescription.Text) ? null : _txtDescription.Text.Trim();
}

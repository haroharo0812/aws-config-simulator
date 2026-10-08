using System.ComponentModel;
using AwsConfigSim.Core;
using AwsConfigSim.Core.Models;

namespace AwsConfigSim.App.Forms;

/// <summary>保存したネットワークシナリオの一覧。開く・削除ができる。</summary>
public sealed class NetworkScenarioListForm : Form
{
    private readonly SimulatorServices _services;
    private readonly DataGridView _grid = new();
    private readonly Label _lblCount = new();

    public NetworkScenarioListForm(SimulatorServices services)
    {
        _services = services;

        Text = "保存済みのネットワークシナリオ";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(900, 480);
        ClientSize = new Size(1080, 560);
        Font = new Font("Yu Gothic UI", 9F);

        _grid.Dock = DockStyle.Fill;
        UiHelpers.ApplyGridStyle(_grid);
        _grid.MultiSelect = false;
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Accept(); };

        _grid.Columns.Add(UiHelpers.TextColumn("colId", "ID", nameof(Row.ScenarioId), 50,
            align: DataGridViewContentAlignment.MiddleRight));
        _grid.Columns.Add(UiHelpers.TextColumn("colName", "名前", nameof(Row.ScenarioName), 260,
            DataGridViewAutoSizeColumnMode.Fill));
        _grid.Columns.Add(UiHelpers.TextColumn("colDevice", "接続元", nameof(Row.Device), 170));
        _grid.Columns.Add(UiHelpers.TextColumn("colMethod", "接続方式", nameof(Row.Method), 200));
        _grid.Columns.Add(UiHelpers.TextColumn("colPath", "経路", nameof(Row.Path), 200));
        _grid.Columns.Add(UiHelpers.TextColumn("colVerdict", "判定", nameof(Row.Verdict), 80));
        _grid.Columns.Add(UiHelpers.TextColumn("colRtt", "遅延", nameof(Row.Rtt), 70,
            align: DataGridViewContentAlignment.MiddleRight));
        _grid.Columns.Add(UiHelpers.TextColumn("colAws", "AWS 月額", nameof(Row.Aws), 100,
            align: DataGridViewContentAlignment.MiddleRight));
        _grid.Columns.Add(UiHelpers.TextColumn("colCircuit", "回線 月額", nameof(Row.Circuit), 100,
            align: DataGridViewContentAlignment.MiddleRight));
        _grid.Columns.Add(UiHelpers.TextColumn("colUpdated", "更新", nameof(Row.Updated), 130));

        var buttons = new Panel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(10, 8, 10, 8) };

        var open = new Button { Text = "開く(&O)", Width = 110, Height = 30, Location = new Point(10, 8) };
        open.Click += (_, _) => Accept();

        var delete = new Button { Text = "削除(&D)", Width = 110, Height = 30, Location = new Point(130, 8) };
        delete.Click += (_, _) => DeleteSelected();

        var close = new Button
        {
            Text = "閉じる(&C)",
            Width = 110,
            Height = 30,
            Location = new Point(250, 8),
            DialogResult = DialogResult.Cancel,
        };

        _lblCount.AutoSize = false;
        _lblCount.Location = new Point(380, 14);
        _lblCount.Size = new Size(600, 22);

        buttons.Controls.AddRange(new Control[] { open, delete, close, _lblCount });

        Controls.Add(_grid);
        Controls.Add(buttons);
        CancelButton = close;

        Reload();
    }

    /// <summary>開くことにしたシナリオの ID。</summary>
    public int? SelectedId { get; private set; }

    private void Reload()
    {
        var rows = _services.Networks.GetScenarios().Select(s => new Row(s)).ToList();
        _grid.DataSource = new BindingList<Row>(rows);
        _lblCount.Text = rows.Count == 0
            ? "保存済みのシナリオはありません。"
            : $"{rows.Count:N0} 件。行をダブルクリックすると開きます。";
    }

    private void Accept()
    {
        if (_grid.CurrentRow?.DataBoundItem is not Row row) return;
        SelectedId = row.ScenarioId;
        DialogResult = DialogResult.OK;
        Close();
    }

    private void DeleteSelected()
    {
        if (_grid.CurrentRow?.DataBoundItem is not Row row) return;

        var answer = MessageBox.Show(this,
            $"「{row.ScenarioName}」を削除します。よろしいですか?",
            "シナリオの削除", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (answer != DialogResult.OK) return;

        _services.Networks.Delete(row.ScenarioId);
        Reload();
    }

    private sealed class Row
    {
        public Row(NetworkScenarioSummary s)
        {
            ScenarioId = s.ScenarioId;
            ScenarioName = s.ScenarioName;
            Device = s.DeviceNameJa ?? s.DeviceCode;
            Method = s.MethodNameJa ?? s.MethodCode;
            Path = string.Join(" / ", new[] { s.LocationNameJa, s.PartnerNameJa }
                .Where(x => !string.IsNullOrWhiteSpace(x)));
            Verdict = s.Verdict switch
            {
                "blocked" => "不可",
                "conditional" => "条件付き",
                _ => "可",
            };
            Rtt = $"{s.TotalRttMs:N0} ms";
            Aws = UiHelpers.FormatMoney(s.AwsMonthly, s.CurrencyCode);
            Circuit = UiHelpers.FormatMoney(s.CircuitMonthlyJpy, "JPY");
            Updated = s.UpdatedAt.ToString("yyyy-MM-dd HH:mm");
        }

        public int ScenarioId { get; }
        public string ScenarioName { get; }
        public string Device { get; }
        public string Method { get; }
        public string Path { get; }
        public string Verdict { get; }
        public string Rtt { get; }
        public string Aws { get; }
        public string Circuit { get; }
        public string Updated { get; }
    }
}

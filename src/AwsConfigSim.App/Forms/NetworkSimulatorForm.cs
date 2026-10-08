using System.ComponentModel;
using System.Text;
using AwsConfigSim.Core;
using AwsConfigSim.Core.Models;
using AwsConfigSim.Core.Network;

namespace AwsConfigSim.App.Forms;

/// <summary>
/// 機能 (7)：ネットワーク疎通コストと経路の確認。
///
/// 接続元のデバイス・接続方式・Direct Connect のロケーションとパートナーを選ぶと、
/// 経路の区間・到達できるかどうか・月額費用の内訳を出す。
/// AWS が公開していない値 (回線費用や遅延) は「想定」と明示する。
/// </summary>
public sealed class NetworkSimulatorForm : Form
{
    private readonly SimulatorServices _services;
    private readonly AwsRegion _region;
    private readonly string _currency;
    private readonly NetworkMasters _masters;
    private readonly NetworkPathSimulator _simulator;

    private ComboBox _cboDevice = null!;
    private ComboBox _cboMethod = null!;
    private ComboBox _cboLocation = null!;
    private ComboBox _cboPartner = null!;
    private ComboBox _cboBandwidth = null!;
    private ComboBox _cboRedundancy = null!;
    private NumericUpDown _numGb = null!;
    private NumericUpDown _numDevices = null!;
    private NumericUpDown _numHours = null!;
    private NumericUpDown _numMessages = null!;
    private NumericUpDown _numMessageKb = null!;
    private GroupBox _grpIot = null!;
    private Label _lblDeviceNote = null!;
    private Label _lblMethodNote = null!;

    private Label _lblVerdict = null!;
    private Label _lblSummary = null!;
    private TabControl _tabs = null!;
    private DataGridView _gridFindings = null!;
    private DataGridView _gridLegs = null!;
    private DataGridView _gridCosts = null!;
    private Label _lblCostTotal = null!;
    private TextBox _txtDetail = null!;

    private bool _loading = true;
    private NetworkScenarioResult? _result;
    private int? _scenarioId;

    public NetworkSimulatorForm(SimulatorServices services, AwsRegion region, string currency)
    {
        _services = services;
        _region = region;
        _currency = currency;
        _masters = services.NetworkMasters;
        _simulator = services.CreateNetworkSimulator();

        Text = "(7) ネットワーク疎通コストと経路の確認";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(1180, 760);
        ClientSize = new Size(1420, 900);
        Font = new Font("Yu Gothic UI", 9F);

        Controls.Add(BuildBody());
        Controls.Add(BuildStatus());
        Controls.Add(BuildToolStrip());

        LoadMasters();
        _loading = false;
        Recalculate();
    }

    // ---------------------------------------------------------------- 組み立て

    private ToolStrip BuildToolStrip()
    {
        var strip = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 2, 6, 2) };

        strip.Items.Add(new ToolStripButton("再計算(&R)", null, (_, _) => Recalculate()));
        strip.Items.Add(new ToolStripSeparator());
        strip.Items.Add(new ToolStripButton("このシナリオを保存(&S)...", null, (_, _) => SaveScenario()));
        strip.Items.Add(new ToolStripButton("保存済みシナリオ(&O)...", null, (_, _) => OpenScenario()));
        strip.Items.Add(new ToolStripSeparator());
        strip.Items.Add(new ToolStripButton("CSV に書き出す(&E)...", null, (_, _) => ExportCsv()));
        strip.Items.Add(new ToolStripSeparator());
        strip.Items.Add(new ToolStripLabel($"リージョン: {_region.RegionLabel} [{_region.ArmRegionName}] / 通貨: {_currency}"));

        return strip;
    }

    private Control BuildBody()
    {
        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 6,
        };

        split.Panel1.Controls.Add(BuildConditions());
        split.Panel2.Controls.Add(BuildResults());
        UiHelpers.SetSplitterRatio(split, 0.30, 360, 600);

        return split;
    }

    private Control BuildConditions()
    {
        var host = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(12) };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            Padding = new Padding(0, 0, 8, 0),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var title = new Label
        {
            Text = "接続の条件",
            Font = UiHelpers.HeaderFont,
            ForeColor = UiHelpers.AccentColor,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 8),
        };
        layout.Controls.Add(title);
        layout.SetColumnSpan(title, 2);

        _cboDevice = NewCombo();
        _cboDevice.SelectedIndexChanged += (_, _) => OnDeviceChanged();
        AddRow(layout, "接続元", _cboDevice);

        _lblDeviceNote = NewNote();
        AddNote(layout, _lblDeviceNote);

        _cboMethod = NewCombo();
        _cboMethod.SelectedIndexChanged += (_, _) => OnMethodChanged();
        AddRow(layout, "接続方式", _cboMethod);

        _lblMethodNote = NewNote();
        AddNote(layout, _lblMethodNote);

        _cboLocation = NewCombo();
        _cboLocation.SelectedIndexChanged += (_, _) => OnLocationChanged();
        AddRow(layout, "DX ロケーション", _cboLocation);

        _cboPartner = NewCombo();
        _cboPartner.SelectedIndexChanged += (_, _) => Recalculate();
        AddRow(layout, "接続パートナー", _cboPartner);

        _cboBandwidth = NewCombo();
        _cboBandwidth.SelectedIndexChanged += (_, _) => Recalculate();
        AddRow(layout, "帯域 (Mbps)", _cboBandwidth);

        _cboRedundancy = NewCombo();
        foreach (var code in NetworkRedundancy.All) _cboRedundancy.Items.Add(NetworkRedundancy.Label(code));
        _cboRedundancy.SelectedIndex = 0;
        _cboRedundancy.SelectedIndexChanged += (_, _) => Recalculate();
        AddRow(layout, "冗長構成", _cboRedundancy);

        _numGb = NewNumeric(0, 10_000_000, 100);
        AddRow(layout, "月間下り (GB)", _numGb);

        _numDevices = NewNumeric(1, 1_000_000, 10);
        AddRow(layout, "台数 / 同時接続", _numDevices);

        _numHours = NewNumeric(0, 24, 8);
        AddRow(layout, "接続時間 (時間/日)", _numHours);

        host.Controls.Add(BuildIotGroup());
        host.Controls.Add(layout);

        return host;
    }

    private Control BuildIotGroup()
    {
        _grpIot = new GroupBox
        {
            Text = "IoT の送信条件",
            Dock = DockStyle.Top,
            Height = 104,
            Padding = new Padding(10, 6, 10, 6),
            Margin = new Padding(0, 8, 0, 0),
            Visible = false,
        };

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _numMessages = NewNumeric(1, 10_000_000, 1440);
        AddRow(layout, "メッセージ数/日", _numMessages);

        _numMessageKb = NewNumeric(0.1m, 1024, 1, decimals: 1);
        AddRow(layout, "1 件の大きさ (KB)", _numMessageKb);

        _grpIot.Controls.Add(layout);
        return _grpIot;
    }

    private Control BuildResults()
    {
        var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };

        _lblVerdict = new Label
        {
            Dock = DockStyle.Top,
            Height = 42,
            Font = new Font("Yu Gothic UI", 12F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(12, 0, 0, 0),
        };

        _lblSummary = new Label
        {
            Dock = DockStyle.Top,
            Height = 46,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(12, 0, 0, 0),
            BackColor = UiHelpers.PanelColor,
        };

        var tabs = new TabControl { Dock = DockStyle.Fill };
        _tabs = tabs;

        var pageFindings = new TabPage("判定") { Padding = new Padding(6) };
        _gridFindings = NewGrid();
        _gridFindings.Columns.Add(UiHelpers.TextColumn("colLevel", "区分", nameof(FindingRow.Level), 60));
        _gridFindings.Columns.Add(UiHelpers.TextColumn("colFTitle", "項目", nameof(FindingRow.Title), 300));
        _gridFindings.Columns.Add(UiHelpers.TextColumn("colFDetail", "内容", nameof(FindingRow.Detail), 400,
            DataGridViewAutoSizeColumnMode.Fill));
        _gridFindings.Columns.Add(UiHelpers.TextColumn("colFAssumed", "想定値", nameof(FindingRow.AssumedMark), 70,
            align: DataGridViewContentAlignment.MiddleCenter));
        _gridFindings.SelectionChanged += (_, _) => ShowDetail();
        _gridFindings.CellDoubleClick += (_, e) => OpenFindingSource(e.RowIndex);
        pageFindings.Controls.Add(_gridFindings);

        var pageLegs = new TabPage("経路") { Padding = new Padding(6) };
        _gridLegs = NewGrid();
        _gridLegs.Columns.Add(UiHelpers.TextColumn("colSeq", "#", nameof(LegRow.SeqNo), 40,
            align: DataGridViewContentAlignment.MiddleRight));
        _gridLegs.Columns.Add(UiHelpers.TextColumn("colKind", "区分", nameof(LegRow.Kind), 110));
        _gridLegs.Columns.Add(UiHelpers.TextColumn("colName", "区間", nameof(LegRow.Name), 240));
        _gridLegs.Columns.Add(UiHelpers.TextColumn("colDetail", "内容", nameof(LegRow.Detail), 360,
            DataGridViewAutoSizeColumnMode.Fill));
        _gridLegs.Columns.Add(UiHelpers.TextColumn("colRtt", "遅延 (ms)", nameof(LegRow.Rtt), 80,
            align: DataGridViewContentAlignment.MiddleRight));
        _gridLegs.Columns.Add(UiHelpers.TextColumn("colBw", "帯域 (Mbps)", nameof(LegRow.Bandwidth), 100,
            align: DataGridViewContentAlignment.MiddleRight));
        _gridLegs.Columns.Add(UiHelpers.TextColumn("colEnc", "暗号化", nameof(LegRow.Encrypted), 60,
            align: DataGridViewContentAlignment.MiddleCenter));
        pageLegs.Controls.Add(_gridLegs);

        var pageCosts = new TabPage("費用") { Padding = new Padding(6) };
        _gridCosts = NewGrid();
        _gridCosts.Columns.Add(UiHelpers.TextColumn("colPayer", "支払先", nameof(CostRow.Payer), 90));
        _gridCosts.Columns.Add(UiHelpers.TextColumn("colItem", "項目", nameof(CostRow.ItemName), 330,
            DataGridViewAutoSizeColumnMode.Fill));
        _gridCosts.Columns.Add(UiHelpers.TextColumn("colSku", "SKU", nameof(CostRow.SkuName), 230));
        _gridCosts.Columns.Add(UiHelpers.TextColumn("colUnitPrice", "単価", nameof(CostRow.UnitPriceText), 110,
            align: DataGridViewContentAlignment.MiddleRight));
        _gridCosts.Columns.Add(UiHelpers.TextColumn("colQty", "数量", nameof(CostRow.QuantityText), 110,
            align: DataGridViewContentAlignment.MiddleRight));
        _gridCosts.Columns.Add(UiHelpers.TextColumn("colMonthly", "月額", nameof(CostRow.MonthlyText), 120,
            align: DataGridViewContentAlignment.MiddleRight));
        _gridCosts.Columns.Add(UiHelpers.TextColumn("colCAssumed", "想定値", nameof(CostRow.AssumedMark), 70,
            align: DataGridViewContentAlignment.MiddleCenter));
        _gridCosts.SelectionChanged += (_, _) => ShowDetail();

        _lblCostTotal = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 36,
            TextAlign = ContentAlignment.MiddleRight,
            Font = UiHelpers.StrongFont,
            Padding = new Padding(0, 0, 12, 0),
        };
        pageCosts.Controls.Add(_gridCosts);
        pageCosts.Controls.Add(_lblCostTotal);

        tabs.TabPages.Add(pageFindings);
        tabs.TabPages.Add(pageLegs);
        tabs.TabPages.Add(pageCosts);
        tabs.SelectedIndexChanged += (_, _) => ShowDetail();

        _txtDetail = new TextBox
        {
            Dock = DockStyle.Bottom,
            Height = 92,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = SystemColors.Window,
            BorderStyle = BorderStyle.FixedSingle,
        };

        host.Controls.Add(tabs);
        host.Controls.Add(_txtDetail);
        host.Controls.Add(_lblSummary);
        host.Controls.Add(_lblVerdict);

        return host;
    }

    private StatusStrip BuildStatus()
    {
        var strip = new StatusStrip();
        strip.Items.Add(new ToolStripStatusLabel(
            "「想定」の列に ● が付く行は、AWS が公開していない値を使っています。実際の見積もりは各社へ確認してください。")
        {
            Spring = true,
            TextAlign = ContentAlignment.MiddleLeft,
        });
        return strip;
    }

    private static ComboBox NewCombo() => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        Dock = DockStyle.Fill,
        Margin = new Padding(0, 2, 0, 6),
    };

    private static NumericUpDown NewNumeric(decimal min, decimal max, decimal value, int decimals = 0) => new()
    {
        Minimum = min,
        Maximum = max,
        Value = value,
        DecimalPlaces = decimals,
        Increment = decimals > 0 ? 0.1m : 1m,
        ThousandsSeparator = true,
        Dock = DockStyle.Fill,
        Margin = new Padding(0, 2, 0, 6),
    };

    private static Label NewNote() => new()
    {
        AutoSize = false,
        Height = 48,
        Dock = DockStyle.Fill,
        ForeColor = Color.FromArgb(90, 105, 120),
        Margin = new Padding(0, 0, 0, 8),
    };

    private void AddRow(TableLayoutPanel layout, string caption, Control control)
    {
        layout.Controls.Add(new Label
        {
            Text = caption,
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0, 2, 6, 6),
        });
        layout.Controls.Add(control);
        if (control is NumericUpDown) control.Width = 140;
    }

    private static void AddNote(TableLayoutPanel layout, Label note)
    {
        layout.Controls.Add(new Label { Text = string.Empty, AutoSize = true });
        layout.Controls.Add(note);
    }

    private DataGridView NewGrid()
    {
        var grid = new DataGridView { Dock = DockStyle.Fill };
        UiHelpers.ApplyGridStyle(grid);
        grid.MultiSelect = false;
        return grid;
    }

    // ---------------------------------------------------------------- マスターの読み込み

    private void LoadMasters()
    {
        foreach (var d in _masters.Devices) _cboDevice.Items.Add(d);
        if (_cboDevice.Items.Count > 0) _cboDevice.SelectedIndex = 0;

        foreach (var l in _masters.Locations) _cboLocation.Items.Add(l);

        FillMethods();
        FillBandwidths();
    }

    private void FillMethods()
    {
        var device = _cboDevice.SelectedItem as DeviceProfile;
        var keep = (_cboMethod.SelectedItem as ConnectionMethod)?.MethodCode;

        _cboMethod.Items.Clear();
        if (device is null) return;

        foreach (var m in _masters.Methods)
        {
            var level = _masters.FindSupport(device.DeviceCode, m.MethodCode)?.SupportLevel ?? 2;
            _cboMethod.Items.Add(new MethodItem(m, level));
        }

        var index = -1;
        if (keep is not null)
        {
            index = _cboMethod.Items.Cast<MethodItem>()
                .ToList()
                .FindIndex(i => i.Method.MethodCode == keep);
        }
        if (index < 0)
        {
            index = _cboMethod.Items.Cast<MethodItem>().ToList().FindIndex(i => i.Level == 2);
        }
        _cboMethod.SelectedIndex = index >= 0 ? index : 0;
    }

    private void FillBandwidths()
    {
        var method = CurrentMethod;
        var keep = _cboBandwidth.SelectedItem as BandwidthItem;

        _cboBandwidth.Items.Clear();

        decimal[] values = method?.MethodCode switch
        {
            "dx-dedicated" or "s2s-vpn-over-dx" => new decimal[] { 1000, 10000, 100000 },
            "dx-hosted" => new decimal[] { 50, 100, 200, 300, 400, 500, 1000, 2000, 5000, 10000 },
            "s2s-vpn" => new decimal[] { 100, 500, 1000, 1250 },
            "s2s-vpn-lbt" => new decimal[] { 1000, 2000, 5000 },
            _ => new decimal[] { 10, 50, 100, 300, 500, 1000 },
        };

        foreach (var v in values) _cboBandwidth.Items.Add(new BandwidthItem(v));

        var index = keep is null ? -1
            : _cboBandwidth.Items.Cast<BandwidthItem>().ToList().FindIndex(i => i.Mbps == keep.Mbps);
        _cboBandwidth.SelectedIndex = index >= 0 ? index : Math.Min(values.Length - 1, values.Length / 2);
    }

    private void FillPartners()
    {
        var method = CurrentMethod;
        var location = _cboLocation.SelectedItem as DxLocation;
        var keep = (_cboPartner.SelectedItem as DxPartner)?.PartnerCode;

        _cboPartner.Items.Clear();
        if (location is null || method is null || !method.NeedsDxLocation)
        {
            _cboPartner.Enabled = false;
            return;
        }

        _cboPartner.Enabled = true;
        var hostedOnly = method.MethodCode == "dx-hosted";
        foreach (var p in _masters.PartnersAt(location.LocationCode, hostedOnly)) _cboPartner.Items.Add(p);

        if (_cboPartner.Items.Count == 0) return;

        var index = keep is null ? -1
            : _cboPartner.Items.Cast<DxPartner>().ToList().FindIndex(p => p.PartnerCode == keep);
        _cboPartner.SelectedIndex = index >= 0 ? index : 0;
    }

    // ---------------------------------------------------------------- 入力の変化

    private DeviceProfile? CurrentDevice => _cboDevice.SelectedItem as DeviceProfile;

    private ConnectionMethod? CurrentMethod => (_cboMethod.SelectedItem as MethodItem)?.Method;

    private void OnDeviceChanged()
    {
        if (_loading) return;
        _loading = true;
        FillMethods();
        _loading = false;

        UpdateNotes();
        OnMethodChanged();
    }

    private void OnMethodChanged()
    {
        if (_loading) return;
        _loading = true;

        var m = CurrentMethod;
        var needsDx = m?.NeedsDxLocation == true || m?.MethodCode == "iot-privatelink";
        _cboLocation.Enabled = needsDx;
        if (needsDx && _cboLocation.SelectedIndex < 0 && _cboLocation.Items.Count > 0)
            _cboLocation.SelectedIndex = 0;

        _grpIot.Visible = m?.Category == "IoT";
        // 帯域の指定が効くのは拠点をまるごとつなぐ方式だけ。
        // 端末からの接続では、その端末の回線速度がそのまま経路の太さになる。
        _cboBandwidth.Enabled = m is not null && NetworkPathSimulator.IsSiteCircuit(m);
        FillBandwidths();
        FillPartners();

        UpdateNotes();

        _loading = false;
        Recalculate();
    }

    private void OnLocationChanged()
    {
        if (_loading) return;
        _loading = true;
        FillPartners();
        _loading = false;
        Recalculate();
    }

    // ---------------------------------------------------------------- 計算と表示

    private NetworkScenarioRequest BuildRequest() => new()
    {
        ScenarioName = string.Empty,
        RegionId = _region.RegionId,
        RegionName = _region.ArmRegionName,
        CurrencyCode = _currency,
        DeviceCode = CurrentDevice?.DeviceCode ?? string.Empty,
        MethodCode = CurrentMethod?.MethodCode ?? string.Empty,
        DxLocationCode = _cboLocation.Enabled ? (_cboLocation.SelectedItem as DxLocation)?.LocationCode : null,
        DxPartnerCode = _cboPartner.Enabled ? (_cboPartner.SelectedItem as DxPartner)?.PartnerCode : null,
        BandwidthMbps = (_cboBandwidth.SelectedItem as BandwidthItem)?.Mbps ?? 1000,
        MonthlyGb = _numGb.Value,
        DeviceCount = (int)_numDevices.Value,
        Redundancy = NetworkRedundancy.All[Math.Max(0, _cboRedundancy.SelectedIndex)],
        ConnectedHoursPerDay = _numHours.Value,
        MessagesPerDevicePerDay = _numMessages.Value,
        MessageSizeKb = _numMessageKb.Value,
    };

    private void Recalculate()
    {
        if (_loading) return;
        if (CurrentDevice is null || CurrentMethod is null) return;

        try
        {
            _result = _simulator.Simulate(BuildRequest());
            Render(_result);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "計算に失敗しました", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void Render(NetworkScenarioResult r)
    {
        UpdateNotes();

        _lblVerdict.Text = r.VerdictLabel;
        (_lblVerdict.BackColor, _lblVerdict.ForeColor) = r.Verdict switch
        {
            "blocked" => (Color.FromArgb(253, 231, 233), Color.FromArgb(168, 24, 44)),
            "conditional" => (Color.FromArgb(255, 244, 206), Color.FromArgb(133, 77, 14)),
            _ => (Color.FromArgb(223, 246, 221), Color.FromArgb(16, 124, 16)),
        };

        var bottleneck = r.BottleneckLeg;
        _lblSummary.Text =
            $"想定の往復遅延: {r.TotalRttMs:N0} ms　/　経路で最も細い区間: "
            + (bottleneck is null ? "上限なし" : $"{bottleneck.BandwidthMbps:N0} Mbps ({bottleneck.LegName})")
            + $"　/　経路全体の暗号化: {(r.IsFullyEncrypted ? "あり" : "一部なし")}\n"
            + $"AWS 月額: {UiHelpers.FormatMoney(r.AwsMonthly, r.Request.CurrencyCode)}"
            + $"　/　回線側 月額 (想定): {UiHelpers.FormatMoney(r.CircuitMonthlyJpy, "JPY")}";

        _gridFindings.DataSource = new BindingList<FindingRow>(
            r.Findings.Select(f => new FindingRow(f)).ToList());

        // 指摘が無いときは空のグリッドより経路を見せたほうが分かりやすい。
        if (_tabs is not null)
            _tabs.SelectedIndex = r.Findings.Count == 0 ? 1 : 0;

        _gridLegs.DataSource = new BindingList<LegRow>(
            r.Legs.Select(l => new LegRow(l)).ToList());

        _gridCosts.DataSource = new BindingList<CostRow>(
            r.Costs.Select(c => new CostRow(c)).ToList());

        _lblCostTotal.Text =
            $"AWS 合計 {UiHelpers.FormatMoney(r.AwsMonthly, r.Request.CurrencyCode)} / 月"
            + $"　　回線側 合計 (想定) {UiHelpers.FormatMoney(r.CircuitMonthlyJpy, "JPY")} / 月";

        ShowDetail();
    }

    /// <summary>選んだ接続元と接続方式の要点を、コンボの下に出す。</summary>
    private void UpdateNotes()
    {
        var d = CurrentDevice;
        _lblDeviceNote.Text = d is null ? string.Empty
            : $"{d.Category} / {d.AccessName}" + Environment.NewLine
            + $"想定: 下り {d.DownlinkMbps:N0} Mbps・上り {d.UplinkMbps:N0} Mbps・往復 {d.AssumedRttMs:N0} ms";

        var m = CurrentMethod;
        _lblMethodNote.Text = m is null ? string.Empty
            : $"{m.Category} / {m.Transport}" + Environment.NewLine + $"暗号化: {m.Encryption}";
    }

    private void ShowDetail()
    {
        var text = string.Empty;

        if (_gridFindings.CurrentRow?.DataBoundItem is FindingRow f)
            text = $"[{f.Level}] {f.Title}\r\n{f.Detail}" + (f.Source is null ? string.Empty : $"\r\n出典: {f.Source}");

        if (_gridCosts.Focused && _gridCosts.CurrentRow?.DataBoundItem is CostRow c)
            text = $"{c.ItemName}\r\n{c.Basis}";

        if (_gridLegs.Focused && _gridLegs.CurrentRow?.DataBoundItem is LegRow l)
            text = $"{l.Kind} / {l.Name}\r\n{l.Detail}";

        _txtDetail.Text = text;
    }

    private void OpenFindingSource(int rowIndex)
    {
        if (rowIndex < 0 || _gridFindings.Rows[rowIndex].DataBoundItem is not FindingRow f) return;
        if (!string.IsNullOrWhiteSpace(f.Source)) UiHelpers.OpenUrl(f.Source, this);
    }

    // ---------------------------------------------------------------- 保存と書き出し

    private void SaveScenario()
    {
        if (_result is null) return;

        var suggested = _result.Request.ScenarioName;
        if (string.IsNullOrWhiteSpace(suggested))
        {
            suggested = $"{CurrentDevice?.DeviceNameJa} × {CurrentMethod?.MethodNameJa} "
                      + DateTime.Now.ToString("yyyyMMdd-HHmmss");
        }

        using var dialog = new ScenarioNameForm(suggested, _result.Request.Description);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        _result.Request.ScenarioName = dialog.ScenarioName;
        _result.Request.Description = dialog.Description;

        if (_services.Networks.ScenarioNameExists(dialog.ScenarioName, _scenarioId))
        {
            var answer = MessageBox.Show(this,
                $"「{dialog.ScenarioName}」は既にあります。上書きしますか?",
                "シナリオの保存", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (answer != DialogResult.OK) return;
        }

        try
        {
            _scenarioId = _services.Networks.Save(_result, _scenarioId);
            MessageBox.Show(this, $"シナリオ {_scenarioId} として保存しました。",
                "シナリオの保存", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "保存に失敗しました", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OpenScenario()
    {
        using var dialog = new NetworkScenarioListForm(_services);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.SelectedId is null) return;

        var request = _services.Networks.LoadRequest(dialog.SelectedId.Value);
        if (request is null) return;

        ApplyRequest(request);
        _scenarioId = dialog.SelectedId;
    }

    private void ApplyRequest(NetworkScenarioRequest request)
    {
        _loading = true;
        try
        {
            SelectCombo(_cboDevice, i => (i as DeviceProfile)?.DeviceCode == request.DeviceCode);
            FillMethods();
            SelectCombo(_cboMethod, i => (i as MethodItem)?.Method.MethodCode == request.MethodCode);

            var m = CurrentMethod;
            _cboLocation.Enabled = m?.NeedsDxLocation == true || m?.MethodCode == "iot-privatelink";
            _grpIot.Visible = m?.Category == "IoT";
            _cboBandwidth.Enabled = m is not null && NetworkPathSimulator.IsSiteCircuit(m);

            SelectCombo(_cboLocation, i => (i as DxLocation)?.LocationCode == request.DxLocationCode);
            FillBandwidths();
            SelectCombo(_cboBandwidth, i => (i as BandwidthItem)?.Mbps == request.BandwidthMbps);
            FillPartners();
            SelectCombo(_cboPartner, i => (i as DxPartner)?.PartnerCode == request.DxPartnerCode);

            _numGb.Value = Clamp(_numGb, request.MonthlyGb);
            _numDevices.Value = Clamp(_numDevices, request.DeviceCount);
            _numHours.Value = Clamp(_numHours, request.ConnectedHoursPerDay);
            _numMessages.Value = Clamp(_numMessages, request.MessagesPerDevicePerDay);
            _numMessageKb.Value = Clamp(_numMessageKb, request.MessageSizeKb);

            var redundancy = Array.IndexOf(NetworkRedundancy.All, request.Redundancy);
            _cboRedundancy.SelectedIndex = redundancy >= 0 ? redundancy : 0;
        }
        finally
        {
            _loading = false;
        }

        Recalculate();
        if (_result is not null)
        {
            _result.Request.ScenarioName = request.ScenarioName;
            _result.Request.Description = request.Description;
        }
    }

    private static decimal Clamp(NumericUpDown n, decimal value) => Math.Clamp(value, n.Minimum, n.Maximum);

    private static void SelectCombo(ComboBox combo, Func<object?, bool> match)
    {
        for (var i = 0; i < combo.Items.Count; i++)
        {
            if (match(combo.Items[i]))
            {
                combo.SelectedIndex = i;
                return;
            }
        }
        if (combo.Items.Count > 0 && combo.SelectedIndex < 0) combo.SelectedIndex = 0;
    }

    private void ExportCsv()
    {
        if (_result is null) return;

        using var dialog = new SaveFileDialog
        {
            Title = "ネットワーク経路シミュレーションの書き出し",
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"network-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
            InitialDirectory = _services.ExportRoot,
        };

        Directory.CreateDirectory(_services.ExportRoot);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            File.WriteAllText(dialog.FileName, BuildCsv(_result), new UTF8Encoding(true));
            MessageBox.Show(this, $"書き出しました。\n{dialog.FileName}", "CSV に書き出す",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "書き出しに失敗しました", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>条件・経路・判定・費用を 1 本の CSV にまとめる。Excel で開く前提で BOM を付ける。</summary>
    internal static string BuildCsv(NetworkScenarioResult r)
    {
        var sb = new StringBuilder();

        sb.AppendLine("区分,項目,値1,値2,値3,値4,想定");
        sb.AppendLine(Row("条件", "接続元", r.Device?.DeviceNameJa, r.Device?.AccessName, string.Empty, string.Empty, string.Empty));
        sb.AppendLine(Row("条件", "接続方式", r.Method?.MethodNameJa, r.Method?.Transport, r.Method?.Encryption, string.Empty, string.Empty));
        sb.AppendLine(Row("条件", "DX ロケーション", r.Location?.LocationNameJa, r.Partner?.PartnerNameJa,
            r.PartnerLocation?.CapacitySymbol, string.Empty, string.Empty));
        sb.AppendLine(Row("条件", "帯域 (Mbps)", r.Request.BandwidthMbps.ToString("N0"),
            NetworkRedundancy.Label(r.Request.Redundancy), string.Empty, string.Empty, string.Empty));
        sb.AppendLine(Row("条件", "月間下り (GB)", r.Request.MonthlyGb.ToString("N0"),
            $"台数 {r.Request.DeviceCount:N0}", $"接続 {r.Request.ConnectedHoursPerDay:N0} 時間/日", string.Empty, string.Empty));
        sb.AppendLine(Row("結果", "判定", r.VerdictLabel, $"往復遅延 {r.TotalRttMs:N0} ms",
            $"最小帯域 {r.BottleneckMbps:N0} Mbps", r.IsFullyEncrypted ? "全区間暗号化" : "一部暗号化なし", string.Empty));

        foreach (var l in r.Legs)
        {
            sb.AppendLine(Row("経路", $"{l.SeqNo}. {l.LegKind}", l.LegName, l.Detail,
                $"{l.RttMs:N0} ms", $"{l.BandwidthMbps:N0} Mbps", l.IsAssumed ? "想定" : string.Empty));
        }

        foreach (var f in r.Findings)
        {
            sb.AppendLine(Row("判定", f.LevelLabel, f.Title, f.Detail, f.SourceUrl, string.Empty,
                f.IsAssumed ? "想定" : string.Empty));
        }

        foreach (var c in r.Costs)
        {
            sb.AppendLine(Row("費用", c.Payer, c.ItemName, c.SkuName,
                $"{c.UnitPrice} {c.UnitName}", $"{c.MonthlyCost:N4} {c.CurrencyCode}",
                c.IsAssumed ? "想定" : string.Empty));
        }

        sb.AppendLine(Row("合計", "AWS", r.AwsMonthly.ToString("N4"), r.Request.CurrencyCode, string.Empty, string.Empty, string.Empty));
        sb.AppendLine(Row("合計", "回線事業者 (想定)", r.CircuitMonthlyJpy.ToString("N0"), "JPY", string.Empty, string.Empty, "想定"));

        return sb.ToString();

        static string Row(params string?[] cells) =>
            string.Join(",", cells.Select(c => Quote(c ?? string.Empty)));

        static string Quote(string s) =>
            s.Contains(',') || s.Contains('"') || s.Contains('\n')
                ? "\"" + s.Replace("\"", "\"\"").Replace("\r\n", " ").Replace("\n", " ") + "\""
                : s;
    }

    // ---------------------------------------------------------------- 画面検証用

    internal NetworkScenarioResult? AutomationResult => _result;

    internal void AutomationSelect(string deviceCode, string methodCode,
                                   string? locationCode = null, string? partnerCode = null,
                                   decimal? bandwidthMbps = null)
    {
        var request = BuildRequest();
        request.DeviceCode = deviceCode;
        request.MethodCode = methodCode;
        request.DxLocationCode = locationCode;
        request.DxPartnerCode = partnerCode;
        if (bandwidthMbps is not null) request.BandwidthMbps = bandwidthMbps.Value;
        ApplyRequest(request);
    }

    // ---------------------------------------------------------------- 表示用の行

    private sealed class MethodItem
    {
        public MethodItem(ConnectionMethod method, int level)
        {
            Method = method;
            Level = level;
        }

        public ConnectionMethod Method { get; }
        public int Level { get; }

        public override string ToString()
        {
            var mark = Level switch { 2 => "○", 1 => "△", _ => "×" };
            return $"{mark} {Method.MethodNameJa}";
        }
    }

    private sealed class BandwidthItem
    {
        public BandwidthItem(decimal mbps) => Mbps = mbps;

        public decimal Mbps { get; }

        public override string ToString() =>
            Mbps >= 1000 ? $"{Mbps / 1000:N0} Gbps ({Mbps:N0} Mbps)" : $"{Mbps:N0} Mbps";
    }

    private sealed class FindingRow
    {
        public FindingRow(NetworkFinding f)
        {
            Level = f.LevelLabel;
            Title = f.Title;
            Detail = f.Detail;
            Source = f.SourceUrl;
            AssumedMark = f.IsAssumed ? "●" : string.Empty;
        }

        public string Level { get; }
        public string Title { get; }
        public string Detail { get; }
        public string? Source { get; }
        public string AssumedMark { get; }
    }

    private sealed class LegRow
    {
        public LegRow(NetworkLeg l)
        {
            SeqNo = l.SeqNo;
            Kind = l.LegKind;
            Name = l.LegName;
            Detail = l.Detail ?? string.Empty;
            Rtt = l.RttMs == 0 ? "-" : l.RttMs.ToString("N0");
            Bandwidth = l.BandwidthMbps == 0 ? "-" : l.BandwidthMbps.ToString("N0");
            Encrypted = l.IsEncrypted ? "あり" : "-";
        }

        public int SeqNo { get; }
        public string Kind { get; }
        public string Name { get; }
        public string Detail { get; }
        public string Rtt { get; }
        public string Bandwidth { get; }
        public string Encrypted { get; }
    }

    private sealed class CostRow
    {
        public CostRow(NetworkCostItem c)
        {
            Payer = c.Payer;
            ItemName = c.ItemName;
            SkuName = c.SkuName ?? "-";
            UnitPriceText = c.UnitPrice == 0 ? "-"
                : $"{MainForm.FormatUnitPrice(c.UnitPrice)} / {c.UnitName}";
            QuantityText = c.Quantity.ToString("N0");
            MonthlyText = UiHelpers.FormatMoney(c.MonthlyCost, c.CurrencyCode);
            AssumedMark = c.IsAssumed ? "●" : string.Empty;
            Basis = c.Basis ?? string.Empty;
        }

        public string Payer { get; }
        public string ItemName { get; }
        public string SkuName { get; }
        public string UnitPriceText { get; }
        public string QuantityText { get; }
        public string MonthlyText { get; }
        public string AssumedMark { get; }
        public string Basis { get; }
    }
}

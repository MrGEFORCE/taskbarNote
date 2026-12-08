using System.Drawing.Text;
using TaskbarNote.Models;

namespace TaskbarNote.UI;

/// <summary>
/// 位置与外观设置窗口：位置/长度/垂直偏移/字号用拖动条，其余用下拉与单选框。
/// 任何改动都会立刻作用到任务栏便签，取消则整体回退。
/// </summary>
internal sealed class SettingsForm : Form
{
    private readonly int _limitDip;
    private readonly AppConfig _source;

    private readonly TrackBar _startBar;
    private readonly TrackBar _widthBar;
    private readonly TrackBar _verticalBar;
    private readonly TrackBar _sizeSingleBar;
    private readonly TrackBar _sizeTwoBar;
    private readonly Label _startValue;
    private readonly Label _widthValue;
    private readonly Label _verticalValue;
    private readonly Label _sizeSingleValue;
    private readonly Label _sizeTwoValue;
    private readonly ComboBox _fontBox;
    private readonly ComboBox _weightBox;
    private readonly RadioButton _clickSingle;
    private readonly RadioButton _clickDouble;
    private readonly RadioButton _styleSmooth;
    private readonly RadioButton _styleCrisp;
    private readonly CheckBox _followTheme;
    private readonly Panel _colorPreview;
    private readonly CheckBox _autoStart;

    private Color _customColor;
    private bool _syncing;

    /// <summary>改动时实时上报当前界面构成的配置。</summary>
    public event Action<AppConfig>? PreviewChanged;

    public SettingsForm(AppConfig config, int limitDip)
    {
        _source = config;
        _limitDip = Math.Max(AppConfig.MinWidth * 2, limitDip);
        _customColor = SafeParseColor(config.CustomTextColor, Color.FromArgb(255, 243, 243, 243));

        Text = "位置与外观设置";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        TopMost = true;
        ClientSize = new Size(440, 552);
        Font = new Font("Microsoft YaHei UI", 9f);

        int start = Math.Clamp(config.OffsetX, 0, Math.Max(0, _limitDip - AppConfig.MinWidth));
        int width = Math.Clamp(config.Width, AppConfig.MinWidth, Math.Max(AppConfig.MinWidth, _limitDip - start));
        int vertical = Math.Clamp(config.VerticalOffset, -12, 12);
        int sizeSingle = Math.Clamp(config.FontSizeSingle, 8, 32);
        int sizeTwo = Math.Clamp(config.FontSizeTwo, 8, 32);

        // ---------- 横向起点 ----------
        AddLabel("横向起点", 16, 22);
        _startBar = MakeBar(8, 0, Math.Max(1, _limitDip - AppConfig.MinWidth), 2, start);
        _startValue = AddValueLabel(306, 22);
        _startValue.Text = $"{start} px";

        // ---------- 便签长度 ----------
        AddLabel("便签长度", 16, 66);
        _widthBar = MakeBar(52, AppConfig.MinWidth, Math.Max(AppConfig.MinWidth + 1, _limitDip), 4, width);
        _widthValue = AddValueLabel(306, 66);
        _widthValue.Text = $"{width} px";

        // ---------- 垂直偏移 ----------
        AddLabel("垂直偏移", 16, 110);
        _verticalBar = MakeBar(96, -12, 12, 1, vertical);
        _verticalValue = AddValueLabel(306, 110);
        _verticalValue.Text = FormatOffset(vertical);

        // ---------- 范围提示 ----------
        var hint = new Label
        {
            Left = 100,
            Top = 142,
            Width = 320,
            Height = 48,
            ForeColor = SystemColors.GrayText,
            Font = new Font("Microsoft YaHei UI", 8.5f),
            Text = $"可用范围仅限屏幕左侧 1/3（{_limitDip} px）。\r\n"
                 + "垂直偏移取负值上移、正值下移，用于平衡上下留白。\r\n"
                 + "所有改动都会立刻反映到任务栏便签上，取消则回退。",
        };
        Controls.Add(hint);
        hint.BringToFront();

        // ---------- 字体分组 ----------
        Controls.Add(new Label
        {
            Text = "字体",
            Left = 16,
            Top = 202,
            Width = 300,
            Height = 20,
            ForeColor = SystemColors.GrayText,
            Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold),
        });

        AddLabel("字体族", 16, 226);
        _fontBox = new ComboBox
        {
            Left = 100,
            Top = 222,
            Width = 200,
            DropDownStyle = ComboBoxStyle.DropDown,
            AutoCompleteMode = AutoCompleteMode.SuggestAppend,
            AutoCompleteSource = AutoCompleteSource.ListItems,
            MaxDropDownItems = 18,
        };
        foreach (string name in EnumerateFontFamilies())
            _fontBox.Items.Add(name);
        _fontBox.Text = config.FontFamily;
        _fontBox.TextChanged += (_, _) => SyncFromSliders();
        _fontBox.SelectedIndexChanged += (_, _) => SyncFromSliders();
        Controls.Add(_fontBox);

        // ---------- 单行字号 ----------
        AddLabel("单行字号", 16, 264);
        _sizeSingleBar = MakeBar(250, 8, 32, 1, sizeSingle);
        _sizeSingleValue = AddValueLabel(306, 264);
        _sizeSingleValue.Text = $"{sizeSingle} px";

        // ---------- 双行字号 ----------
        AddLabel("双行字号", 16, 308);
        _sizeTwoBar = MakeBar(294, 8, 32, 1, sizeTwo);
        _sizeTwoValue = AddValueLabel(306, 308);
        _sizeTwoValue.Text = $"{sizeTwo} px";

        // ---------- 字重 ----------
        AddLabel("字重", 16, 352);
        _weightBox = new ComboBox
        {
            Left = 100,
            Top = 348,
            Width = 200,
            DropDownStyle = ComboBoxStyle.DropDownList,
        };
        _weightBox.Items.AddRange(new object[]
        {
            "Thin 极细 (100)",
            "Light 细 (300)",
            "Regular 常规 (400)",
            "Medium 中等 (500)",
            "SemiBold 半粗 (600)",
            "Bold 粗 (700)",
        });
        _weightBox.SelectedIndex = WeightToIndex(config.FontWeight);
        _weightBox.SelectedIndexChanged += (_, _) => SyncFromSliders();
        Controls.Add(_weightBox);

        // ---------- 文字风格 ----------
        AddLabel("文字风格", 16, 386);
        _styleSmooth = new RadioButton
        {
            Text = "平滑",
            Left = 100,
            Top = 382,
            Width = 76,
            Checked = !config.CrispText,
        };
        _styleCrisp = new RadioButton
        {
            Text = "点阵硬边",
            Left = 180,
            Top = 382,
            Width = 100,
            Checked = config.CrispText,
        };
        _styleSmooth.CheckedChanged += (_, _) => SyncFromSliders();
        _styleCrisp.CheckedChanged += (_, _) => SyncFromSliders();
        Controls.Add(_styleSmooth);
        Controls.Add(_styleCrisp);

        // ---------- 文字颜色 ----------
        AddLabel("文字颜色", 16, 420);
        _followTheme = new CheckBox
        {
            Text = "跟随系统主题",
            Left = 100,
            Top = 416,
            Width = 120,
            Checked = config.FollowSystemTheme,
        };
        _followTheme.CheckedChanged += (_, _) => UpdateColorState();
        Controls.Add(_followTheme);

        _colorPreview = new Panel
        {
            Left = 224,
            Top = 417,
            Width = 34,
            Height = 22,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = _customColor,
            Cursor = Cursors.Hand,
        };
        _colorPreview.Click += (_, _) => PickColor();
        Controls.Add(_colorPreview);

        var colorButton = new Button { Text = "选择…", Left = 266, Top = 414, Width = 76, Height = 26 };
        colorButton.Click += (_, _) => PickColor();
        Controls.Add(colorButton);

        // ---------- 点击行为 ----------
        AddLabel("点击行为", 16, 454);
        _clickSingle = new RadioButton { Text = "单击编辑", Left = 100, Top = 450, Width = 90, Checked = config.ClickToEdit };
        _clickDouble = new RadioButton { Text = "双击编辑", Left = 194, Top = 450, Width = 90, Checked = !config.ClickToEdit };
        Controls.Add(_clickSingle);
        Controls.Add(_clickDouble);

        // ---------- 开机自启 ----------
        _autoStart = new CheckBox
        {
            Text = "开机自启动",
            Left = 16,
            Top = 480,
            Width = 160,
            Checked = Native.TaskbarHelper.IsAutoStartEnabled(),
        };
        Controls.Add(_autoStart);

        // ---------- 按钮 ----------
        var ok = new Button { Text = "确定", Left = 246, Top = 512, Width = 84, Height = 30, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "取消", Left = 338, Top = 512, Width = 84, Height = 30, DialogResult = DialogResult.Cancel };
        Controls.Add(ok);
        Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;

        UpdateColorState();
    }

    public bool AutoStartChecked => _autoStart.Checked;

    /// <summary>点击确定后生成的新配置。</summary>
    public AppConfig BuildConfig(AppConfig source)
    {
        AppConfig cfg = source.Copy();
        cfg.OffsetX = _startBar.Value;
        cfg.Width = _widthBar.Value;
        cfg.VerticalOffset = _verticalBar.Value;
        cfg.FontFamily = string.IsNullOrWhiteSpace(_fontBox.Text) ? AppConfig.DefaultFontFamily : _fontBox.Text.Trim();
        cfg.FontSizeSingle = _sizeSingleBar.Value;
        cfg.FontSizeTwo = _sizeTwoBar.Value;
        cfg.FontWeight = IndexToWeight(_weightBox.SelectedIndex);
        cfg.CrispText = _styleCrisp.Checked;
        cfg.FollowSystemTheme = _followTheme.Checked;
        cfg.CustomTextColor = $"#{_customColor.R:X2}{_customColor.G:X2}{_customColor.B:X2}";
        cfg.ClickToEdit = _clickSingle.Checked;
        return cfg;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Native.Win32Api.ForceForeground(Handle);
    }

    /// <summary>把「起点 + 长度」约束在屏幕 1/3 范围内，更新数值标签，然后上报预览。</summary>
    private void SyncFromSliders()
    {
        if (_syncing)
            return;

        _syncing = true;
        try
        {
            int start = _startBar.Value;
            int width = _widthBar.Value;
            int maxWidth = Math.Max(AppConfig.MinWidth, _limitDip - start);

            if (width > maxWidth)
            {
                width = maxWidth;
                _widthBar.Value = width;
            }

            if (start + width > _limitDip)
            {
                start = Math.Max(0, _limitDip - width);
                _startBar.Value = start;
            }

            _startValue.Text = $"{start} px";
            _widthValue.Text = $"{width} px";
            _verticalValue.Text = FormatOffset(_verticalBar.Value);
            _sizeSingleValue.Text = $"{_sizeSingleBar.Value} px";
            _sizeTwoValue.Text = $"{_sizeTwoBar.Value} px";

            PreviewChanged?.Invoke(BuildConfig(_source));
        }
        finally
        {
            _syncing = false;
        }
    }

    private TrackBar MakeBar(int top, int min, int max, int smallChange, int value)
    {
        var bar = new TrackBar
        {
            Left = 100,
            Top = top,
            Width = 200,
            Height = 45,
            Minimum = min,
            Maximum = Math.Max(min + 1, max),
            TickStyle = TickStyle.None,
            SmallChange = smallChange,
            LargeChange = Math.Max(smallChange, 4),
            Value = Math.Clamp(value, min, Math.Max(min + 1, max)),
        };
        bar.Scroll += (_, _) => SyncFromSliders();
        bar.ValueChanged += (_, _) => SyncFromSliders();
        Controls.Add(bar);
        return bar;
    }

    private static int WeightToIndex(int weight)
    {
        int[] weights = { 100, 300, 400, 500, 600, 700 };
        int best = 2;
        int bestDiff = int.MaxValue;
        for (int i = 0; i < weights.Length; i++)
        {
            int diff = Math.Abs(weights[i] - weight);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                best = i;
            }
        }
        return best;
    }

    private static int IndexToWeight(int index)
    {
        int[] weights = { 100, 300, 400, 500, 600, 700 };
        return index >= 0 && index < weights.Length ? weights[index] : 400;
    }

    private static IEnumerable<string> EnumerateFontFamilies()
    {
        var names = new List<string>();
        try
        {
            using var fonts = new InstalledFontCollection();
            foreach (FontFamily family in fonts.Families)
            {
                if (!string.IsNullOrWhiteSpace(family.Name))
                    names.Add(family.Name);
            }
        }
        catch
        {
            // 枚举失败就不填列表，用户仍可手输字体名
        }

        names.Sort(StringComparer.CurrentCulture);
        return names;
    }

    private static string FormatOffset(int value) => value > 0 ? $"+{value} px" : $"{value} px";

    private void AddLabel(string text, int left, int top)
    {
        Controls.Add(new Label
        {
            Text = text,
            Left = left,
            Top = top,
            Width = 84,
            Height = 22,
            TextAlign = ContentAlignment.MiddleLeft,
        });
    }

    private Label AddValueLabel(int left, int top)
    {
        var label = new Label
        {
            Left = left,
            Top = top,
            Width = 96,
            Height = 22,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = SystemColors.GrayText,
        };
        Controls.Add(label);
        return label;
    }

    private void UpdateColorState()
    {
        bool custom = !_followTheme.Checked;
        _colorPreview.Enabled = custom;
        _colorPreview.BackColor = custom ? _customColor : SystemColors.Control;
    }

    private void PickColor()
    {
        using var dialog = new ColorDialog
        {
            FullOpen = true,
            Color = _customColor,
            AnyColor = true,
        };

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _customColor = dialog.Color;
            _followTheme.Checked = false;
            _colorPreview.BackColor = _customColor;
            UpdateColorState();
        }
    }

    private static Color SafeParseColor(string? html, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(html))
            return fallback;
        try
        {
            return ColorTranslator.FromHtml(html);
        }
        catch
        {
            return fallback;
        }
    }
}

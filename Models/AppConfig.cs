using System.Drawing;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace TaskbarNote.Models;

/// <summary>
/// 应用配置，便携持久化到 exe 同目录的 config.json
/// </summary>
internal sealed class AppConfig
{
    /// <summary>横向可用范围：屏幕宽度的 1/3（便签右边缘不得超过）。</summary>
    public const double HorizontalLimitRatio = 1.0 / 3.0;

    /// <summary>便签最小宽度（逻辑像素）。</summary>
    public const int MinWidth = 80;

    public string Text { get; set; } = string.Empty;

    /// <summary>起点：距任务栏左边缘的距离（逻辑像素）。</summary>
    public int OffsetX { get; set; } = 6;

    /// <summary>便签宽度（逻辑像素）。起点 + 宽度不得超过屏幕宽度的 1/3。</summary>
    public int Width { get; set; } = 603;

    public bool FollowSystemTheme { get; set; } = true;

    public string CustomTextColor { get; set; } = "#FFFFFF";

    /// <summary>true = 单击进入编辑；false = 双击进入编辑。</summary>
    public bool ClickToEdit { get; set; }

    /// <summary>
    /// 文字垂直偏移（逻辑像素，正数向下）。用于微调上下留白的视觉平衡，
    /// 不同显示器边框厚度不同，需要各自校准。
    /// </summary>
    public int VerticalOffset { get; set; } = 3;

    /// <summary>true = 点阵硬边（与任务栏输入法指示器同种渲染，小字号更锐利）；false = 灰度平滑。</summary>
    public bool CrispText { get; set; }

    /// <summary>字体族名。不存在时由 GDI 自动回退，不会崩。</summary>
    public string FontFamily { get; set; } = DefaultFontFamily;

    /// <summary>单行时字号（em 像素，96dpi 基准）。</summary>
    public int FontSizeSingle { get; set; } = 19;

    /// <summary>双行时字号（em 像素，96dpi 基准）。</summary>
    public int FontSizeTwo { get; set; } = 14;

    /// <summary>字重：100 Thin / 300 Light / 400 Regular / 500 Medium / 600 SemiBold / 700 Bold。</summary>
    public int FontWeight { get; set; } = 500;

    public const string DefaultFontFamily = "Microsoft YaHei UI";

    // ---------------------------------------------------------------- 持久化

    /// <summary>
    /// 便携模式：配置文件与 exe 同目录，不写用户目录、不写注册表。
    /// 单文件发布时 BaseDirectory 即 exe 所在目录。
    /// </summary>
    public static string ConfigDirectory => AppContext.BaseDirectory;

    public static string ConfigPath => Path.Combine(ConfigDirectory, "config.json");

    /// <summary>旧版（≤0.1）把配置放在 %APPDATA%，首次启动时自动迁移。</summary>
    private static string LegacyConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TaskbarNote", "config.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static AppConfig Load()
    {
        try
        {
            MigrateLegacyConfig();

            if (File.Exists(ConfigPath))
            {
                string json = File.ReadAllText(ConfigPath);
                var cfg = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (cfg is not null)
                {
                    cfg.Normalize();
                    return cfg;
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"读取配置失败: {ex.Message}");
        }

        return new AppConfig();
    }

    /// <summary>把旧版用户目录里的配置搬到 exe 同目录，成功后删除旧文件。</summary>
    private static void MigrateLegacyConfig()
    {
        try
        {
            if (File.Exists(ConfigPath) || !File.Exists(LegacyConfigPath))
                return;

            File.Copy(LegacyConfigPath, ConfigPath, overwrite: false);
            File.Delete(LegacyConfigPath);

            string? legacyDir = Path.GetDirectoryName(LegacyConfigPath);
            if (legacyDir is not null && Directory.Exists(legacyDir) && !Directory.EnumerateFileSystemEntries(legacyDir).Any())
                Directory.Delete(legacyDir);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"迁移旧配置失败: {ex.Message}");
        }
    }

    public void Save()
    {
        try
        {
            WriteAtomic(ConfigPath);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"保存配置失败（exe 目录不可写）: {ex.Message}");

            // exe 放在 Program Files 等只读目录时退回到用户目录，避免设置静默丢失
            try
            {
                WriteAtomic(LegacyConfigPath);
            }
            catch (Exception inner)
            {
                System.Diagnostics.Debug.WriteLine($"保存配置失败（回落用户目录）: {inner.Message}");
            }
        }
    }

    private void WriteAtomic(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ConfigDirectory);
        string json = JsonSerializer.Serialize(this, JsonOptions);

        // 原子写入，避免断电/崩溃留下半截文件
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
    }

    public AppConfig Copy() => (AppConfig)MemberwiseClone();

    private void Normalize()
    {
        OffsetX = Math.Clamp(OffsetX, 0, 8000);
        Width = Math.Clamp(Width, MinWidth, 4000);
        VerticalOffset = Math.Clamp(VerticalOffset, -20, 20);
        FontSizeSingle = Math.Clamp(FontSizeSingle, 8, 32);
        FontSizeTwo = Math.Clamp(FontSizeTwo, 8, 32);
        FontWeight = Math.Clamp(FontWeight, 100, 900);
        if (string.IsNullOrWhiteSpace(FontFamily))
            FontFamily = DefaultFontFamily;
    }

    /// <summary>按当前主题/自定义颜色解析实际文字颜色。</summary>
    public Color ResolveTextColor(bool darkTaskbar)
    {
        if (!FollowSystemTheme)
        {
            try
            {
                return ColorTranslator.FromHtml(CustomTextColor);
            }
            catch
            {
                // 忽略非法颜色串，回落到主题色
            }
        }

        return darkTaskbar ? Color.FromArgb(255, 243, 243, 243) : Color.FromArgb(255, 26, 26, 26);
    }
}

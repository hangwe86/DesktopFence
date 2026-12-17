using System.IO;
using System.Text.Json;
using DesktopFence.Models;

namespace DesktopFence.Services;

/// <summary>
/// 系统层：布局持久化。存到 %LOCALAPPDATA%\DesktopFence\layout.json，不写注册表。
/// 读写全程容错——布局文件损坏或不可写时静默降级为空布局，绝不影响程序启动。
/// </summary>
public sealed class LayoutStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _dir;
    private readonly string _file;

    public LayoutStore()
    {
        _dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DesktopFence");
        _file = Path.Combine(_dir, "layout.json");
    }

    /// <summary>布局文件路径，便于排查问题时找到它。</summary>
    public string FilePath => _file;

    /// <summary>
    /// 读取布局。失效条目（文件/文件夹已不存在）在这里清理，不写回磁盘——
    /// 下次保存时自然落盘。返回空布局表示无有效配置。
    /// </summary>
    public LayoutData Load()
    {
        try
        {
            if (!File.Exists(_file))
                return new LayoutData();

            var json = File.ReadAllText(_file);
            var data = JsonSerializer.Deserialize<LayoutData>(json, JsonOptions) ?? new LayoutData();
            data.Fences ??= new List<FenceLayout>();

            // 失效条目清理：路径不再存在的直接剔除。
            foreach (var fence in data.Fences)
            {
                fence.Items ??= new List<string>();
                fence.Items.RemoveAll(p => string.IsNullOrWhiteSpace(p)
                    || (!File.Exists(p) && !Directory.Exists(p)));
            }
            return data;
        }
        catch
        {
            // 文件损坏/读失败 → 当作无布局，保证程序照常启动。
            return new LayoutData();
        }
    }

    /// <summary>写入布局。原子写：先写临时文件再替换，避免中途断电留下半个 JSON。</summary>
    public bool Save(LayoutData data)
    {
        try
        {
            Directory.CreateDirectory(_dir);
            var tmp = _file + ".tmp";
            var json = JsonSerializer.Serialize(data, JsonOptions);
            File.WriteAllText(tmp, json);
            File.Move(tmp, _file, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

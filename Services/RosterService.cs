using System.IO;

namespace SmartTeachPen.Services;

/// <summary>点名名单：一行一个名字，存 %LOCALAPPDATA%\SmartTeachPen\students.txt。</summary>
public static class RosterService
{
    private static readonly string Dir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SmartTeachPen");

    public static string FilePath => Path.Combine(Dir, "students.txt");

    public static readonly string[] Fallback =
    {
        "HelloBang", "张三", "李四", "王五", "赵六", "陈七", "周八", "吴九", "郑十"
    };

    public static string[] Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var names = File.ReadAllLines(FilePath)
                    .Select(x => x.Trim())
                    .Where(x => x.Length > 0)
                    .ToArray();
                if (names.Length > 0) return names;
            }
        }
        catch { }
        return Fallback;
    }

    public static bool Save(IEnumerable<string> names)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var list = names.Select(x => x.Trim()).Where(x => x.Length > 0).Distinct().ToArray();
            if (list.Length == 0) return false;
            File.WriteAllLines(FilePath, list);
            return true;
        }
        catch { return false; }
    }

    /// <summary>多行文本 → 名单（支持中英文逗号、空格、分号分隔）。</summary>
    public static string[] Parse(string text)
        => text.Split(new[] { '\r', '\n', ',', '，', ';', '；', ' ', '\t' },
                StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim())
            .Where(x => x.Length > 0)
            .ToArray();
}

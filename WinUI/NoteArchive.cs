using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Daybook;
[McpServerToolType]
sealed class NoteArchive(string root)
{
    private static readonly EnumerationOptions TopLevel = new()
    {
        AttributesToSkip = FileAttributes.ReparsePoint,
        IgnoreInaccessible = false
    };

    private static bool IsDate(string date) => DateOnly.TryParseExact(date, "yyyy-MM-dd",
        CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    [McpServerTool(Name = "list_note_dates", ReadOnly = true), Description("列出有便签的归档日期，最近的日期在前。")]
    public string[] ListNoteDates()
    {
        if (!Directory.Exists(root)) return [];
        return Directory.EnumerateDirectories(root, "*", TopLevel)
            .Where(dir => IsDate(Path.GetFileName(dir)) && Directory.EnumerateFiles(dir, "*.md", TopLevel).Any())
            .Select(dir => Path.GetFileName(dir)!)
            .OrderDescending(StringComparer.Ordinal).ToArray();
    }

    [McpServerTool(Name = "read_notes", ReadOnly = true), Description("读取指定日期的便签正文与待办状态，最新的便签在前。")]
    public Note[] ReadNotes([Description("归档日期，格式为 yyyy-MM-dd")] string date)
    {
        if (!IsDate(date)) throw new McpException("请输入有效日期，格式为 yyyy-MM-dd。");
        var dir = Path.Combine(root, date);
        if (!Directory.Exists(dir) || File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint)) return [];
        return Directory.EnumerateFiles(dir, "*.md", TopLevel)
            .OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase).Select(path =>
            {
                bool todo = path.EndsWith(".todo.md", StringComparison.OrdinalIgnoreCase);
                return new Note(Path.GetFileName(path), File.ReadAllText(path),
                    todo, todo ? File.Exists(Path.ChangeExtension(path, "done")) : null);
            }).ToArray();
    }
}

sealed record Note(string FileName, string Content, bool IsTodo, bool? Completed);

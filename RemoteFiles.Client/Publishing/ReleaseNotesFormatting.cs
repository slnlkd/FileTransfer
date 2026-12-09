namespace RemoteFiles.Client;

/// <summary>仅识别标题和重点文字，不执行 HTML、链接或其他富文本指令。</summary>
internal static class ReleaseNotesFormatting
{
    internal readonly record struct Part(string Text, bool Bold);

    internal static IEnumerable<Part[]> Parse(string text)
    {
        foreach (string line in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.Contains("**", StringComparison.Ordinal))
            {
                var parts = new List<Part>();
                int offset = 0;
                while (offset < line.Length)
                {
                    int start = line.IndexOf("**", offset, StringComparison.Ordinal);
                    int end = start < 0 ? -1 : line.IndexOf("**", start + 2, StringComparison.Ordinal);
                    if (end < 0) { parts.Add(new(line[offset..], false)); break; }
                    parts.Add(new(line[offset..start], false));
                    parts.Add(new(line[(start + 2)..end], true));
                    offset = end + 2;
                }
                yield return parts.ToArray();
                continue;
            }
            bool bullet = line.TrimStart().StartsWith("- ", StringComparison.Ordinal);
            if (!bullet)
            {
                yield return [new(line, line.Trim().Length is > 0 and <= 32)];
                continue;
            }
            // 兼容历史纯文本说明：强调首个完整要点，后续解释保留次级正文色。
            int split = line.IndexOfAny(['，', '：', '。']);
            int length = split >= 0 && split <= 42 ? split : line.Length <= 44 ? line.Length : 0;
            yield return length > 0 ? [new(line[..length], true), new(line[length..], false)] : [new(line, false)];
        }
    }
}

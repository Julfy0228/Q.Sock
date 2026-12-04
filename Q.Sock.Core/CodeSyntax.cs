namespace Q.Sock.Core;

public sealed record CodeToken(string Text, string Kind);

public static class CodeSyntax
{
    private static readonly HashSet<string> Keywords = new(
        (
            "abstract and as ascending async await base bool boolean break byte case catch char class const continue "
            + "decimal def default delegate delete descending do double else elif enum event except export extends false finally fixed "
            + "float for foreach from function global if implements import in instanceof int interface internal into is let lock long "
            + "namespace native new none not null object of operator or orderby out override package params pass private protected public "
            + "raise readonly record ref return sbyte sealed select set short sizeof stackalloc static string struct super switch synchronized "
            + "this throw throws true try typeof uint ulong unchecked union unsafe ushort using var virtual void volatile when where while with yield "
            + "add all alter asc begin between by cascade check column constraint create database desc distinct drop end exists foreign group having "
            + "index inner insert join key left limit on outer primary references right table top truncate unique update values view "
            + "as associatedtype func guard nil protocol let self defer match fn impl mut pub use trait crate mod dyn move "
            + "export require module import then fi done esac local until unset inline constexpr nullptr template typename"
        ).Split(' ', StringSplitOptions.RemoveEmptyEntries),
        StringComparer.OrdinalIgnoreCase
    );

    public static string? LanguageForFile(string name)
    {
        var extension = Path.GetExtension(name).ToLowerInvariant();
        return extension switch
        {
            ".cs" or ".js" or ".ts" or ".py" or ".php" or ".sql" or ".json" or ".java" or
            ".c" or ".cpp" or ".go" or ".rs" or ".sh" or ".kt" or ".swift" or ".txt" => extension[1..],
            ".h" => "c",
            ".cc" or ".cxx" or ".hpp" => "cpp",
            ".kts" => "kt",
            _ => null,
        };
    }

    public static IEnumerable<CodeToken> Tokenize(string source, string? language)
    {
        var normalized = language?.Trim().Split(' ')[0].ToLowerInvariant();
        if (
            normalized
            is not (
                "cs"
                or "csharp"
                or "js"
                or "javascript"
                or "ts"
                or "typescript"
                or "py"
                or "python"
                or "php"
                or "sql"
                or "json"
                or "java"
                or "cpp"
                or "c"
                or "c++"
                or "go"
                or "rs"
                or "rust"
                or "sh"
                or "bash"
                or "kotlin"
                or "kt"
                or "swift"
            )
        )
        {
            yield return new(source, "plain");
            yield break;
        }
        var index = 0;
        while (index < source.Length)
        {
            var start = index;
            var character = source[index];
            var kind = "plain";
            if (character is '\'' or '"' or '`')
            {
                var quote = character;
                index++;
                while (index < source.Length)
                {
                    var next = source[index++];
                    if (next == '\\' && index < source.Length)
                        index++;
                    else if (next == quote)
                        break;
                }
                var separator = index;
                while (separator < source.Length && char.IsWhiteSpace(source[separator])) separator++;
                kind = normalized == "json" && separator < source.Length && source[separator] == ':' ? "property" : "string";
            }
            else if (
                source.AsSpan(index).StartsWith("//") && normalized is not ("py" or "python" or "sql" or "json" or "sh" or "bash")
                || source.AsSpan(index).StartsWith("--") && normalized == "sql"
                || character == '#' && normalized is "py" or "python" or "php" or "sh" or "bash"
            )
            {
                var end = source.IndexOf('\n', index);
                index = end < 0 ? source.Length : end;
                kind = "comment";
            }
            else if (source.AsSpan(index).StartsWith("/*") && normalized is not ("py" or "python" or "json" or "sh" or "bash"))
            {
                var end = source.IndexOf("*/", index + 2, StringComparison.Ordinal);
                index = end < 0 ? source.Length : end + 2;
                kind = "comment";
            }
            else if (char.IsDigit(character))
            {
                while (
                    index < source.Length
                    && (char.IsLetterOrDigit(source[index]) || source[index] is '.' or '_')
                )
                    index++;
                kind = "number";
            }
            else if (char.IsLetter(character) || character == '_')
            {
                while (
                    index < source.Length
                    && (char.IsLetterOrDigit(source[index]) || source[index] == '_')
                )
                    index++;
                var word = source[start..index];
                var isPythonLiteral = normalized is "py" or "python" && word is "True" or "False" or "None";
                if (isPythonLiteral || (normalized == "sql" || char.IsLower(character)) && Keywords.Contains(word))
                    kind = "keyword";
                else if (normalized != "json")
                {
                    var next = index;
                    while (next < source.Length && source[next] is ' ' or '\t') next++;
                    if (next < source.Length && source[next] == '(')
                        kind = "function";
                    else if (char.IsUpper(character) && normalized != "sql" && index > start + 1)
                        kind = "type";
                }
            }
            else if ("=+-*/%<>!&|^~?:.".Contains(character))
            {
                index++;
                kind = "operator";
            }
            else
                index++;
            yield return new(source[start..index], kind);
        }
    }
}

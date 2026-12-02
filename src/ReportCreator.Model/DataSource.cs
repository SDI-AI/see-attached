using System.Text.RegularExpressions;

namespace ReportCreator.Model;

public enum DataSourceKind
{
    Sql,
    Http
}

public sealed class DataSourceHeader
{
    public string Name { get; set; } = "";

    // The host looks this name up. The file never stores the key.
    public string Secret { get; set; } = "";
}

public sealed class DataSource
{
    public const string DefaultSqlProvider = "Microsoft.Data.SqlClient";

    public string Name { get; set; } = "";

    public DataSourceKind Kind { get; set; } = DataSourceKind.Sql;

    // A name such as "Orders". The host resolves it to a connection string or a base URL.
    public string Connection { get; set; } = "";

    // ADO.NET invariant name. Empty uses SQL Server. SQLite and Postgres register their own factories.
    public string? Provider { get; set; }

    public string? Command { get; set; }

    public string? Url { get; set; }

    // Dot path into the JSON response, such as "rows" or "$.order". Empty uses the whole document.
    public string? JsonPath { get; set; }

    public List<DataSourceHeader>? Headers { get; set; }
}

public static partial class DataSourceRules
{
    public const int MaxSources = 16;

    public const int MaxHeaders = 16;

    public const int MaxCommandLength = 8_000;

    public const int MaxUrlLength = 2_000;

    public static void Validate(ReportDefinition definition, HashSet<string> parameters, List<string> errors)
    {
        definition.DataSources ??= [];
        if (definition.DataSources.Count > MaxSources)
            errors.Add($"A report can declare at most {MaxSources} data sources.");

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in definition.DataSources)
        {
            source.Headers ??= [];
            var label = string.IsNullOrWhiteSpace(source.Name) ? "(unnamed)" : source.Name.Trim();
            if (!ParameterRules.IsName(source.Name))
                errors.Add($"Data source '{label}' needs a name made of letters, digits, and underscores.");
            else if (!names.Add(source.Name))
                errors.Add($"Data source '{source.Name}' is declared more than once.");

            if (!Enum.IsDefined(source.Kind))
            {
                errors.Add($"Data source '{label}' must be sql or http.");
                continue;
            }

            if (LooksLikeCredential(source.Connection))
                errors.Add($"Data source '{label}' must name a connection, such as Orders. The report cannot hold a connection string or a key.");
            else if (source.Kind == DataSourceKind.Sql && !ParameterRules.IsName(source.Connection))
                errors.Add($"Data source '{label}' needs a connection name such as Orders.");
            else if (source.Kind == DataSourceKind.Http && !string.IsNullOrWhiteSpace(source.Connection) && !ParameterRules.IsName(source.Connection))
                errors.Add($"Data source '{label}' connection must be a name such as Orders.");

            if (source.Kind == DataSourceKind.Sql)
                ValidateSql(source, label, parameters, errors);
            else
                ValidateHttp(source, label, parameters, errors);
        }
    }

    public static bool LooksLikeCredential(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        return value.Contains('=')
            || value.Contains(';')
            || value.Contains(' ')
            || value.Contains('@')
            || value.Contains("://", StringComparison.Ordinal)
            || value.Contains('\\');
    }

    public static bool IsSingleSelect(string? command)
    {
        if (string.IsNullOrWhiteSpace(command) || command.Length > MaxCommandLength)
            return false;

        var text = StripLiterals(command).Trim();
        if (text.EndsWith(';'))
            text = text[..^1].TrimEnd();
        if (text.Length == 0 || text.Contains(';'))
            return false;
        if (!StartsWithKeyword(text, "SELECT") && !StartsWithKeyword(text, "WITH"))
            return false;

        foreach (var word in Forbidden)
        {
            if (ContainsWord(text, word))
                return false;
        }

        return true;
    }

    public static List<string> SqlParameters(string? command)
    {
        var names = new List<string>();
        if (string.IsNullOrEmpty(command))
            return names;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var text = command;
        for (var i = 0; i < text.Length; i++)
        {
            if (SkipLiteral(text, ref i))
                continue;
            if (text[i] != '@' || (i > 0 && text[i - 1] == '@'))
                continue;
            var start = i + 1;
            if (start >= text.Length || !IsNameStart(text[start]))
                continue;
            var end = start + 1;
            while (end < text.Length && IsNamePart(text[end]))
                end++;
            var name = text[start..end];
            if (seen.Add(name))
                names.Add(name);
            i = end - 1;
        }

        return names;
    }

    public static List<string> UrlParameters(string? url)
    {
        var names = new List<string>();
        if (string.IsNullOrEmpty(url))
            return names;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in UrlToken().Matches(url))
        {
            var name = match.Groups["name"].Value;
            if (seen.Add(name))
                names.Add(name);
        }

        return names;
    }

    public static bool IsProviderName(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && name.Length <= 128
        && ProviderName().IsMatch(name);

    public static bool IsJsonPath(string? path) =>
        string.IsNullOrWhiteSpace(path) || JsonPath().IsMatch(path);

    public static bool IsHeaderName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 64 && HeaderName().IsMatch(name);

    private static void ValidateSql(DataSource source, string label, HashSet<string> parameters, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(source.Command))
            errors.Add($"Data source '{label}' needs a SELECT query.");
        else if (!IsSingleSelect(source.Command))
            errors.Add($"Data source '{label}' query must be a single SELECT.");

        if (!string.IsNullOrWhiteSpace(source.Provider) && !IsProviderName(source.Provider))
            errors.Add($"Data source '{label}' provider must be an ADO.NET name such as {DataSource.DefaultSqlProvider}.");

        foreach (var name in SqlParameters(source.Command))
        {
            if (!parameters.Contains(name))
                errors.Add($"Data source '{label}' uses @{name}, which is not a report parameter.");
        }
    }

    private static void ValidateHttp(DataSource source, string label, HashSet<string> parameters, List<string> errors)
    {
        var url = source.Url?.Trim() ?? "";
        if (url.Length == 0 || url.Length > MaxUrlLength)
            errors.Add($"Data source '{label}' needs an http or https URL.");
        else if (!UrlTemplateIsSafe(url, out var problem))
            errors.Add($"Data source '{label}' {problem}.");
        else if (!url.Contains("://", StringComparison.Ordinal) && string.IsNullOrWhiteSpace(source.Connection))
            errors.Add($"Data source '{label}' needs a connection name that holds the base URL.");

        if (!IsJsonPath(source.JsonPath))
            errors.Add($"Data source '{label}' JSON path must be a dotted name such as rows or $.order.");

        foreach (var name in UrlParameters(url))
        {
            if (!parameters.Contains(name))
                errors.Add($"Data source '{label}' uses {{{name}}}, which is not a report parameter.");
        }

        if (url.Contains('{') && UrlToken().Replace(url, "x").Contains('{'))
            errors.Add($"Data source '{label}' has a placeholder that is not a parameter name.");

        source.Headers ??= [];
        if (source.Headers.Count > MaxHeaders)
            errors.Add($"Data source '{label}' can set at most {MaxHeaders} headers.");
        foreach (var header in source.Headers)
        {
            if (!IsHeaderName(header.Name) || ReservedHeader(header.Name))
                errors.Add($"Data source '{label}' has a header name that is not allowed.");
            if (LooksLikeCredential(header.Secret) || !ParameterRules.IsName(header.Secret))
                errors.Add($"Data source '{label}' header '{header.Name}' must name a secret. The report cannot hold the key.");
        }
    }

    private static bool UrlTemplateIsSafe(string url, out string problem)
    {
        problem = "";
        var probe = UrlToken().Replace(url, "x");
        if (probe.Contains('@') && probe.Contains("://", StringComparison.Ordinal))
        {
            var authority = Authority(probe);
            if (authority.Contains('@'))
            {
                problem = "URL cannot include a password";
                return false;
            }
        }

        if (probe.StartsWith("/", StringComparison.Ordinal))
            return true;
        if (!Uri.TryCreate(probe, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            problem = "URL must be http or https";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            problem = "URL cannot include a password";
            return false;
        }

        return true;
    }

    private static string Authority(string url)
    {
        var start = url.IndexOf("://", StringComparison.Ordinal);
        if (start < 0)
            return "";
        var rest = url[(start + 3)..];
        var slash = rest.IndexOf('/');
        return slash >= 0 ? rest[..slash] : rest;
    }

    private static bool ReservedHeader(string name) =>
        name.Equals("Host", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Connection", StringComparison.OrdinalIgnoreCase);

    private static string StripLiterals(string command)
    {
        var stripped = new System.Text.StringBuilder(command.Length);
        for (var i = 0; i < command.Length; i++)
        {
            if (SkipLiteral(command, ref i))
            {
                stripped.Append(' ');
                continue;
            }

            stripped.Append(command[i]);
        }

        return stripped.ToString();
    }

    private static bool SkipLiteral(string text, ref int i)
    {
        var c = text[i];
        if (c == '-' && i + 1 < text.Length && text[i + 1] == '-')
        {
            i += 2;
            while (i < text.Length && text[i] != '\n')
                i++;
            return true;
        }

        if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
        {
            i += 2;
            while (i + 1 < text.Length && !(text[i] == '*' && text[i + 1] == '/'))
                i++;
            if (i < text.Length)
                i++;
            return true;
        }

        if (c != '\'')
            return false;

        i++;
        while (i < text.Length)
        {
            if (text[i] == '\'' && i + 1 < text.Length && text[i + 1] == '\'')
            {
                i += 2;
                continue;
            }

            if (text[i] == '\'')
                break;
            i++;
        }

        return true;
    }

    private static bool StartsWithKeyword(string text, string word) =>
        text.StartsWith(word, StringComparison.OrdinalIgnoreCase)
        && (text.Length == word.Length || !IsNamePart(text[word.Length]));

    private static bool ContainsWord(string text, string word)
    {
        for (var i = 0; i <= text.Length - word.Length; i++)
        {
            if (IsWordAt(text, i, word))
                return true;
        }

        return false;
    }

    private static bool IsWordAt(string text, int index, string word)
    {
        if (!text.AsSpan(index, word.Length).Equals(word, StringComparison.OrdinalIgnoreCase))
            return false;
        if (index > 0 && IsNamePart(text[index - 1]))
            return false;
        var end = index + word.Length;
        return end >= text.Length || !IsNamePart(text[end]);
    }

    private static bool IsNameStart(char character) =>
        character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or '_';

    private static bool IsNamePart(char character) =>
        IsNameStart(character) || character is >= '0' and <= '9';

    private static readonly string[] Forbidden =
    [
        "INSERT", "UPDATE", "DELETE", "MERGE", "DROP", "ALTER", "CREATE",
        "EXEC", "EXECUTE", "TRUNCATE", "GRANT", "REVOKE", "INTO", "BACKUP", "RESTORE"
    ];

    [GeneratedRegex(@"\{(?:param\.)?(?<name>[A-Za-z_][A-Za-z0-9_]*)\}")]
    private static partial Regex UrlToken();

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9]*(\\.[A-Za-z][A-Za-z0-9]*)+$")]
    private static partial Regex ProviderName();

    [GeneratedRegex(@"^(\$(\.[A-Za-z_][A-Za-z0-9_]*)*|[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*)$")]
    private static partial Regex JsonPath();

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9-]*$")]
    private static partial Regex HeaderName();
}

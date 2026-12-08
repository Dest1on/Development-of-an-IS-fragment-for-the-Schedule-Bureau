using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NpgsqlTypes;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Data;

internal sealed record ReportSelect(string Sql, IReadOnlyList<(NpgsqlDbType Type, object Value)> Parameters)
{
    private const string Source = "расписание";
    private static readonly HashSet<string> Fields = new(StringComparer.OrdinalIgnoreCase)
    {
        "дата", "начало", "конец", "дисциплина", "вид", "аудитория", "группы", "преподаватели"
    };
    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "select", "distinct", "from", "where", "group", "by", "having", "order", "asc", "desc", "as",
        "null", "nulls", "first", "last", "limit", "offset", "and", "or", "not", "is", "in",
        "between", "like", "ilike", "true", "false"
    };
    private static readonly HashSet<string> Functions = new(StringComparer.OrdinalIgnoreCase)
        { "count", "min", "max", "sum", "avg", "lower", "upper", "coalesce" };
    private static readonly Regex TokenPattern = new("""
        \G\s*(?:(?<value>'(?:[^']|'')*')|(?<quoted>"(?:[^"]|"")*")|(?<word>[\p{L}_][\p{L}\p{Nd}_]*)|(?<number>[0-9]+(?:\.[0-9]+)?)|(?<symbol><>|<=|>=|!=|[(),;=*+/%<>-]))
        """, RegexOptions.CultureInvariant);
    private static readonly Regex AliasPattern = new(@"^[\p{L}_][\p{L}\p{Nd}_]*$", RegexOptions.CultureInvariant);

    public static ReportSelect Parse(string input)
    {
        var tokens = Tokenize(input.Trim());
        if (tokens.Count == 0 || !tokens[0].IsKeyword("select") || tokens.Count(t => t.IsKeyword("select")) != 1)
        {
            throw new DocumentOperationException("Введите один запрос SELECT к таблице «расписание».");
        }
        var from = tokens.FindIndex(t => t.IsKeyword("from"));
        if (from <= 1 || from + 1 >= tokens.Count || tokens.Count(t => t.IsKeyword("from")) != 1 ||
            !tokens[from + 1].IsIdentifier(Source))
        {
            throw new DocumentOperationException("Укажите FROM расписание.");
        }
        var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < from; i++)
        {
            if (!tokens[i].IsKeyword("as")) { continue; }
            if (i + 1 >= from || !tokens[i + 1].Identifier ||
                !AliasPattern.IsMatch(tokens[i + 1].Value) || Encoding.UTF8.GetByteCount(tokens[i + 1].Value) > 63)
            {
                throw new DocumentOperationException("После AS укажите имя столбца из букв, цифр и подчёркиваний.");
            }
            aliases[tokens[i + 1].Value] = tokens[i + 1].Value;
        }

        var sql = new List<string>(tokens.Count);
        var parameters = new List<(NpgsqlDbType, object)>();
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (i == from + 1)
            {
                if (i + 1 < tokens.Count && !IsClause(tokens[i + 1]))
                {
                    throw new DocumentOperationException("После FROM расписание можно указать фильтр, группировку или сортировку.");
                }
                sql.Add(Quote(Source));
            }
            else if (i > 0 && i < from && tokens[i - 1].IsKeyword("as"))
            {
                sql.Add(Quote(token.Value));
            }
            else if (token.Kind is "value" or "number")
            {
                parameters.Add(Literal(token));
                sql.Add("$" + (parameters.Count + 1).ToString(CultureInfo.InvariantCulture));
            }
            else if (token.Kind == "symbol")
            {
                sql.Add(token.Value);
            }
            else if (token.Kind == "word" && Keywords.Contains(token.Value))
            {
                sql.Add(token.Value.ToUpperInvariant());
            }
            else if (token.Kind == "word" && Functions.Contains(token.Value) && i + 1 < tokens.Count && tokens[i + 1].Value == "(")
            {
                sql.Add(token.Value.ToLowerInvariant());
            }
            else if (i + 1 < tokens.Count && tokens[i + 1].Value == "(")
            {
                throw new DocumentOperationException("Для вычислений доступны COUNT, MIN, MAX, SUM, AVG, LOWER, UPPER и COALESCE.");
            }
            else if (Fields.Contains(token.Value))
            {
                sql.Add(Quote(token.Value.ToLowerInvariant()));
            }
            else if (aliases.TryGetValue(token.Value, out var alias))
            {
                sql.Add(Quote(alias));
            }
            else
            {
                throw new DocumentOperationException("Проверьте имена полей и команды. Доступные поля перечислены над редактором.");
            }
        }
        return new ReportSelect(string.Join(' ', sql), parameters);
    }

    private static List<Token> Tokenize(string input)
    {
        if (input.Length > 6000) { throw new DocumentOperationException("Запрос должен содержать до 6000 символов."); }
        var tokens = new List<Token>();
        for (var offset = 0; offset < input.Length;)
        {
            var match = TokenPattern.Match(input, offset);
            if (!match.Success) { throw new DocumentOperationException($"Проверьте символы запроса возле позиции {offset + 1}."); }
            offset += match.Length;
            if (match.Groups["symbol"].Value == ";")
            {
                if (offset == input.Length) { break; }
                throw new DocumentOperationException("Выполняется один запрос за раз.");
            }
            if (match.Groups["value"].Success)
            {
                tokens.Add(new Token("value", match.Groups["value"].Value[1..^1].Replace("''", "'")));
            }
            else if (match.Groups["quoted"].Success)
            {
                tokens.Add(new Token("quoted", match.Groups["quoted"].Value[1..^1].Replace("\"\"", "\"")));
            }
            else if (match.Groups["word"].Success) { tokens.Add(new Token("word", match.Groups["word"].Value)); }
            else if (match.Groups["number"].Success) { tokens.Add(new Token("number", match.Groups["number"].Value)); }
            else { tokens.Add(new Token("symbol", match.Groups["symbol"].Value)); }
        }
        return tokens;
    }

    private static bool IsClause(Token token) =>
        token.IsKeyword("where") || token.IsKeyword("group") || token.IsKeyword("having") ||
        token.IsKeyword("order") || token.IsKeyword("limit") || token.IsKeyword("offset");

    private static (NpgsqlDbType, object) Literal(Token token)
    {
        if (token.Kind == "value") { return (NpgsqlDbType.Unknown, token.Value); }
        if (long.TryParse(token.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var integer))
        {
            return (NpgsqlDbType.Bigint, integer);
        }
        if (decimal.TryParse(token.Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
        {
            return (NpgsqlDbType.Numeric, number);
        }
        throw new DocumentOperationException("Число выходит за допустимые пределы.");
    }

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

    private sealed record Token(string Kind, string Value)
    {
        public bool Identifier => Kind is "word" or "quoted";
        public bool IsKeyword(string value) => Kind == "word" && Value.Equals(value, StringComparison.OrdinalIgnoreCase);
        public bool IsIdentifier(string value) => Identifier && Value.Equals(value, StringComparison.OrdinalIgnoreCase);
    }
}

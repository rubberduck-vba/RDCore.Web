using System.Text;

namespace RDCore.Web.Runtime.Data;

// the SQL of a command as it is sent: the names it uses, in order of first use and each once in any case, are replaced with the server's numbered
// parameters. Wrong is what keeps the text from being read for certain, or null: a text that has one is never sent.
internal readonly record struct RDWebSqlText(string Text, IReadOnlyList<string> Names, string? Wrong)
{
    // reads the text as PostgreSQL's lexer does, since an @name left in it is the absolute-value operator before a column of that name. A place that two
    // servers, or two settings of one, read differently is refused.
    public static RDWebSqlText PostgreSql(string sql)
    {
        if (Unsendable(sql))
        {
            return Refused("has a character that can't be sent: a null character, or half of a surrogate pair");
        }

        var names = new List<string>();
        var text = new StringBuilder();
        var copied = 0;
        string? wrong = null;
        for (var i = 0; i < sql.Length && wrong is null;)
        {
            var next = At(sql, i + 1);
            switch (sql[i])
            {
                case '\'':
                    i = EndOfString(sql, i + 1, escapes: false, out wrong);
                    break;
                case '"':
                    i = EndOfQuotedName(sql, i + 1, out wrong);
                    break;
                case '-' when next == '-':
                    i = EndOfLine(sql, i);
                    break;
                case '/' when next == '*':
                    i = EndOfComment(sql, i + 2, out wrong);
                    break;
                case '$' when char.IsAsciiDigit(next):
                    wrong = "has a numbered parameter, such as $1: write @Name";
                    break;
                case '$':
                    i = EndOfDollarQuote(sql, i, out wrong);
                    break;
                case '@' when IsNameStart(next):
                    var end = i + 1;
                    while (IsNamePart(At(sql, end)))
                    {
                        end++;
                    }

                    wrong = WrongAround(sql, i, end);
                    text.Append(sql, copied, i - copied).Append(" $").Append(NumberOf(names, sql[(i + 1)..end]));
                    copied = i = end;
                    break;
                case '@' when char.IsAsciiDigit(next) || next > '\x7f':
                    wrong = "has an @ directly before a character that doesn't start a name: write @Name, or a space after an operator's @";
                    break;
                case var digit when char.IsAsciiDigit(digit):
                    i = EndOfNumber(sql, i, out wrong);
                    break;
                case var letter when IsWordStart(letter):
                    var word = i;
                    i = EndOfWord(sql, i);
                    if (i - word == 1 && letter is ('e' or 'E') && At(sql, i) == '\'')
                    {
                        i = EndOfString(sql, i + 1, escapes: true, out wrong);
                    }

                    break;
                default:
                    i++;
                    break;
            }
        }

        return wrong is not null ? Refused(wrong)
            : names.Count == 0 ? new RDWebSqlText(sql, [], null)
            : new RDWebSqlText(text.Append(sql, copied, sql.Length - copied).ToString(), names, null);
    }

    private static RDWebSqlText Refused(string wrong) => new(string.Empty, [], wrong);

    private static char At(string sql, int index) => index < sql.Length ? sql[index] : '\0';

    private static bool Unsendable(string sql)
    {
        for (var i = 0; i < sql.Length; i++)
        {
            if (char.IsHighSurrogate(sql[i]) && char.IsLowSurrogate(At(sql, i + 1)))
            {
                i++;
            }
            else if (sql[i] == '\0' || char.IsSurrogate(sql[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static int NumberOf(List<string> names, string name)
    {
        var index = names.FindIndex(known => string.Equals(known, name, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            names.Add(name);
            index = names.Count - 1;
        }

        return index + 1;
    }

    private static bool IsNameStart(char c) => c == '_' || char.IsLetter(c);

    private static bool IsNamePart(char c) => IsNameStart(c) || char.IsAsciiDigit(c);

    // to the server, every character past ASCII is a letter, spaces and punctuation included.
    private static bool IsWordStart(char c) => c == '_' || char.IsAsciiLetter(c) || c > '\x7f';

    private static bool IsWordPart(char c) => IsWordStart(c) || char.IsAsciiDigit(c) || c == '$';

    // the name's @ can also end an operator, as in 'ids <@tags': only after the characters that end none of the server's own is it the name's for certain.
    private static string? WrongAround(string sql, int at, int end)
    {
        var before = at > 0 ? sql[at - 1] : ' ';
        if (before is '<' or '@' or '^' or '?' or '&' or '#' or '~' or '!' or '`' || (before == '|' && (at < 2 || sql[at - 2] != '|')))
        {
            return $"has '{before}@' directly before a name: put a space before the @ of a parameter, or after the @ of an operator";
        }

        return IsWordPart(At(sql, end)) ? "has a character directly after a @Name that isn't a part of one" : null;
    }

    private static int EndOfWord(string sql, int from)
    {
        while (IsWordPart(At(sql, from)))
        {
            from++;
        }

        return from;
    }

    // where a number runs into a word, versions of the server differ on where the word starts, and so on what its $ or the quote after it opens.
    private static int EndOfNumber(string sql, int from, out string? wrong)
    {
        wrong = null;
        var end = from;
        while (char.IsAsciiDigit(At(sql, end)))
        {
            end++;
        }

        if (!IsWordStart(At(sql, end)))
        {
            return end;
        }

        var word = end;
        end = EndOfWord(sql, end);
        if (At(sql, end) == '\'' || sql.IndexOf('$', word, end - word) >= 0)
        {
            wrong = "has a number directly before a word and a quote: put a space between them";
        }

        return end;
    }

    // a line ends at a carriage return as at a line feed.
    private static int EndOfLine(string sql, int from) => sql.AsSpan(from).IndexOfAny('\r', '\n') is var length and >= 0 ? from + length : sql.Length;

    // comments nest.
    private static int EndOfComment(string sql, int from, out string? wrong)
    {
        wrong = null;
        var depth = 1;
        while (from < sql.Length)
        {
            var (c, next) = (sql[from], At(sql, from + 1));
            if (c == '/' && next == '*')
            {
                depth++;
                from += 2;
            }
            else if (c == '*' && next == '/')
            {
                from += 2;
                if (--depth == 0)
                {
                    return from;
                }
            }
            else
            {
                from++;
            }
        }

        wrong = "has a comment that never closes";
        return from;
    }

    private static int EndOfQuotedName(string sql, int from, out string? wrong)
    {
        wrong = null;
        for (; from < sql.Length; from++)
        {
            if (sql[from] == '"')
            {
                if (At(sql, from + 1) != '"')
                {
                    return from + 1;
                }

                from++;
            }
        }

        wrong = "has a quoted name that never closes";
        return from;
    }

    // $$...$$ or $tag$...$tag$, whose tag is matched to the letter. A $ that opens neither is a character of its own.
    private static int EndOfDollarQuote(string sql, int from, out string? wrong)
    {
        wrong = null;
        var end = from + 1;
        while (At(sql, end) != '$' && IsWordPart(At(sql, end)))
        {
            end++;
        }

        if (At(sql, end) != '$')
        {
            return from + 1;
        }

        var tag = sql[from..(end + 1)];
        var close = sql.IndexOf(tag, end + 1, StringComparison.Ordinal);
        if (close < 0)
        {
            wrong = "has a dollar quote that never closes";
            return sql.Length;
        }

        return close + tag.Length;
    }

    // the end of a string whose content starts at an index. With escapes, a backslash takes the character after it; without, it does so only on a server
    // whose standard_conforming_strings is off, which changes where the string ends when that character is a quote.
    private static int EndOfString(string sql, int from, bool escapes, out string? wrong)
    {
        wrong = null;
        for (; from < sql.Length; from++)
        {
            if (sql[from] == '\\')
            {
                from++;
                if (!escapes && At(sql, from) == '\'')
                {
                    wrong = "has a backslash directly before a quote, which a server's settings can read two ways: write the string as "
                        + @"E'...', with \\ for each backslash";
                    return from;
                }
            }
            else if (sql[from] == '\'')
            {
                if (At(sql, from + 1) == '\'')
                {
                    from++;
                }
                else if (Continuation(sql, from + 1) is var quote and >= 0)
                {
                    from = quote;
                }
                else
                {
                    return from + 1;
                }
            }
        }

        wrong = "has a string that never closes";
        return from;
    }

    // the opening quote of a string's next part, which has at least one line end before it and only spaces and line comments, or -1.
    private static int Continuation(string sql, int from)
    {
        var isNextLine = false;
        while (from < sql.Length)
        {
            switch (sql[from])
            {
                case '\r' or '\n':
                    isNextLine = true;
                    from++;
                    break;
                case ' ' or '\t' or '\f' or '\v':
                    from++;
                    break;
                case '-' when At(sql, from + 1) == '-':
                    from = EndOfLine(sql, from);
                    break;
                case '\'' when isNextLine:
                    return from;
                default:
                    return -1;
            }
        }

        return -1;
    }
}

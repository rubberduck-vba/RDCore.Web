using RDCore.Web.Runtime.Data;
using System.Data.Common;
using System.Text.Json.Nodes;

namespace RDCore.Web.Tests.Runtime.Data;

/// <summary>
/// The names a command's SQL uses (<see cref="RDWebSqlText"/>), read as PostgreSQL's lexer reads the text: what is sent, or the refusal.
/// </summary>
[TestClass]
public sealed class RDWebSqlTextTests
{
    // executes the text with values for A, B and Été_1, each value being its name: the values sent say which names were read, and in what order.
    private static (RDWebDataOutcome Outcome, FakeDataSource Source) Execute(string sql)
    {
        var source = new FakeDataSource();
        var database = new RDWebDatabase("site", RDWebDataProvider.PostgreSql, new Lazy<DbDataSource>(() => source), 100, null);
        return (database.Execute(sql, new JsonObject { ["A"] = "A", ["b"] = "B", ["Été_1"] = "Été_1" }, default), source);
    }

    private static void AssertSent(string sql, string sent, string names)
    {
        var (outcome, source) = Execute(sql);

        Assert.IsNotNull(outcome.Rows, outcome.Detail);
        Assert.AreEqual(sent, source.CommandText);
        Assert.AreEqual(names, string.Join(' ', source.Parameters.Select(parameter => parameter.Value)));
    }

    [TestMethod]
    [DataRow("@A", " $1", "A", DisplayName = "the whole text")]
    [DataRow("SELECT @b, @A, @B, @a", "SELECT  $1,  $2,  $1,  $2", "B A", DisplayName = "a name used again, in any case")]
    [DataRow("SELECT @ÉTÉ_1", "SELECT  $1", "Été_1", DisplayName = "accents, a digit and an underscore")]
    [DataRow("f(@A,@B)[@A:@B]", "f( $1, $2)[ $1: $2]", "A B", DisplayName = "between punctuation")]
    [DataRow("SELECT @A::uuid", "SELECT  $1::uuid", "A", DisplayName = "before a cast")]
    [DataRow("SELECT a@B", "SELECT a $1", "B", DisplayName = "directly after a word")]
    [DataRow("x=@A OR x>=@B", "x= $1 OR x>= $2", "A B", DisplayName = "directly after a comparison")]
    [DataRow("'%'||@A||'%'", "'%'|| $1||'%'", "A", DisplayName = "directly after a concatenation")]
    [DataRow("d->>@A", "d->> $1", "A", DisplayName = "directly after ->>")]
    [DataRow("a @>@B", "a @> $1", "B", DisplayName = "directly after @>")]
    [DataRow("a <@ @B", "a <@  $1", "B", DisplayName = "after <@ and a space")]
    [DataRow("SELECT 1e5+@A", "SELECT 1e5+ $1", "A", DisplayName = "after a number")]
    public void AName_IsSentAsItsNumber(string sql, string sent, string names) => AssertSent(sql, sent, names);

    [TestMethod]
    [DataRow(@"SELECT version FROM release WHERE notes LIKE '%\_%' ESCAPE '\'", DisplayName = "no @, a backslash before a quote")]
    [DataRow(@"SELECT replace(path, '\', '/') FROM file", DisplayName = "no @, a string that is a backslash")]
    [DataRow("SELECT $1, 'a", DisplayName = "no @, a mistake that the server answers for")]
    [DataRow("a @> b AND a <@ b", DisplayName = "the containment operators")]
    [DataRow("a @@ b", DisplayName = "the match operator")]
    [DataRow("a |@ b", DisplayName = "an operator that ends in @")]
    [DataRow("SELECT @-5, @ 5, @(x), @ x", DisplayName = "the absolute value")]
    [DataRow("SELECT @ x::uuid, a[1:n], :A", DisplayName = "colons")]
    [DataRow("SELECT 0x1F, 1_000, 1.5e-3, @ x", DisplayName = "numbers")]
    [DataRow("SELECT '😀'", DisplayName = "a surrogate pair")]
    [DataRow("SELECT @ a$1", DisplayName = "a word that has $1")]
    public void ATextWithNoName_IsSentAsItIs(string sql) => AssertSent(sql, sql, string.Empty);

    // each text has a place to skip, then @B as a name: a reader that ends the place too early finds any @A in it, and one that ends it too late misses B.
    [TestMethod]
    [DataRow("'@A', ", DisplayName = "a string")]
    [DataRow("'''@A''', ", DisplayName = "a string with doubled quotes")]
    [DataRow(@"'\d@A\\', ", DisplayName = "a string with backslashes")]
    [DataRow("'a'\n'@A', ", DisplayName = "a string continued on the next line")]
    [DataRow(@"e'\\\\@A\\', ", DisplayName = "escaped backslashes")]
    [DataRow(@"E'''@A', ", DisplayName = "a doubled quote with escapes")]
    [DataRow(@"E'\x27@A\047@A\u0027@A\U00000027@A', ", DisplayName = "a quote by its number")]
    [DataRow("E'a'\r'\\\\@A\\\\', ", DisplayName = "escapes continued after a carriage return")]
    [DataRow("E'a' -- it's\r\n\t-- it's\n '@A\\\\', ", DisplayName = "escapes continued after comments")]
    [DataRow(@"U&'@A\0027@A', ", DisplayName = "a string with Unicode escapes")]
    [DataRow("U&\"@A\\0022@A\", ", DisplayName = "a quoted name with Unicode escapes")]
    [DataRow("B'@A', X'@A', N'@A', ", DisplayName = "bit, hexadecimal and national strings")]
    [DataRow("\"@A\"\"@A'\", ", DisplayName = "a quoted name")]
    [DataRow("$$@A'$ $a$ @A$$, ", DisplayName = "a dollar quote")]
    [DataRow("$t$t$ @A $t$, ", DisplayName = "a dollar quote whose content starts like its tag")]
    [DataRow("$t$@A$$ $T$ @A $a$t$, ", DisplayName = "a dollar quote with a tag")]
    [DataRow("$été_1$@A$ete_1$@A$été_1$, ", DisplayName = "a dollar quote with accents in its tag")]
    [DataRow("1$$@A$$, ", DisplayName = "a dollar quote directly after a number")]
    [DataRow("/* @A /* @A */ @A */ ", DisplayName = "a nested comment")]
    [DataRow("/*/ @A **/ ", DisplayName = "a comment that starts with /*/")]
    [DataRow("1 */*@A*/ ", DisplayName = "a comment inside an operator")]
    [DataRow("1 +--@A\n ", DisplayName = "a line comment inside an operator")]
    [DataRow("--@A'\r", DisplayName = "a line comment ended by a carriage return")]
    [DataRow("--@A'\n", DisplayName = "a line comment ended by a line feed")]
    [DataRow("a$b$, ", DisplayName = "a word that has dollars opens no quote")]
    [DataRow("é$b$, ", DisplayName = "a word that starts with an accent has dollars")]
    public void AnAtSignThatStartsNoName_IsLeftAsItIs(string place) => AssertSent($"SELECT {place}@B", $"SELECT {place} $1", "B");

    [TestMethod]
    public void ALineCommentAtTheEnd_IsRead() => AssertSent("SELECT @B --@A", "SELECT  $1 --@A", "B");

    private static void AssertRefused(string sql, string reason)
    {
        var (outcome, source) = Execute(sql);

        Assert.AreEqual((5, 0, (string?)null), (outcome.Number, source.Opened, source.CommandText), outcome.Detail);
        Assert.Contains(reason, outcome.Detail);
    }

    [TestMethod]
    [DataRow("SELECT @B, '@A", "string", DisplayName = "an unclosed string")]
    [DataRow(@"SELECT @B, E'@A\", "string", DisplayName = "an unclosed string with escapes")]
    [DataRow("SELECT @B, 'a'\n'@A", "string", DisplayName = "an unclosed continuation")]
    [DataRow("SELECT @B, \"@A\"\"", "quoted name", DisplayName = "an unclosed quoted name")]
    [DataRow("SELECT @B, $t$@A$T$", "dollar quote", DisplayName = "an unclosed dollar quote")]
    [DataRow("SELECT @B /* /* @A */", "comment", DisplayName = "an unclosed comment")]
    [DataRow(@"SELECT 'C:\', @B", "backslash", DisplayName = "a backslash that standard_conforming_strings decides")]
    [DataRow(@"SELECT E'\'@A', @B", "backslash", DisplayName = "an escaped quote")]
    [DataRow(@"SELECT '\\\' @A '", "backslash", DisplayName = "an odd run of backslashes")]
    [DataRow(@"SELECT 'a\'' @A '", "backslash", DisplayName = "a backslash before a doubled quote")]
    [DataRow("SELECT $1, @A", "$1", DisplayName = "a numbered parameter")]
    [DataRow("SELECT @1", "@Name", DisplayName = "a digit after the @")]
    [DataRow("SELECT @€", "@Name", DisplayName = "a symbol after the @")]
    [DataRow("SELECT @A$", "@Name", DisplayName = "a dollar after a name")]
    [DataRow("SELECT @A€", "@Name", DisplayName = "a symbol after a name")]
    [DataRow("ids <@A", "'<@'", DisplayName = "<@ or a comparison")]
    [DataRow("tsv @@A", "'@@'", DisplayName = "@@ or a name")]
    [DataRow("a |@A", "'|@'", DisplayName = "|@ or a name")]
    [DataRow("a ^@A", "'^@'", DisplayName = "^@ or a name")]
    [DataRow("a &@A", "'&@'", DisplayName = "&@ or a name")]
    [DataRow("a #@A", "'#@'", DisplayName = "#@ or a name")]
    [DataRow("a ~@A", "'~@'", DisplayName = "~@ or a name")]
    [DataRow("a ?@A", "'?@'", DisplayName = "?@ or a name")]
    [DataRow("a !@A", "'!@'", DisplayName = "!@ or a name")]
    [DataRow("a `@A", "'`@'", DisplayName = "`@ or a name")]
    [DataRow("SELECT @-@A", "'-@'", DisplayName = "@-@ or a name")]
    [DataRow("SELECT 1a$b$ @A $b$", "number", DisplayName = "a number, then a word or a dollar quote")]
    public void ATextThatIsNotReadForCertain_IsError5_AndNothingConnects(string sql, string reason) => AssertRefused(sql, reason);

    // not rows, since a test's name can't hold these characters.
    [TestMethod]
    public void ACharacterThatCannotBeSent_IsError5_AndNothingConnects()
    {
        foreach (var character in new[] { '\0', '\ud800', '\udc00' })
        {
            AssertRefused($"SELECT '{character}', @A", "character");
            AssertRefused($"SELECT '{character}'", "character");
        }
    }
}

# 11.0 Databases

The RDWeb library's `Databases` module gives the databases of the host's configuration. A `Database` runs SQL text on its server and returns the rows, all
read. The server is PostgreSQL. It is an RD-VBA addition with no MS-VBAL counterpart.

```vba
Private Const SqlLatestReleases As String = _
    "SELECT version, published_on FROM release WHERE is_public ORDER BY published_on DESC LIMIT 20"

Dim found As RDWeb.Rows
Set found = RDWeb.Databases.Item("site").Execute(SqlLatestReleases)
Dim i As Long
For i = 1 To found.Count
    Debug.Print found(i)("version"), found(i)("published_on")
Next
```

---
## 11.1 Members

|Member|Signature|Rule|
|---|---|---|
|`Databases.Item`|`(Name As String) As Database`|The database of that name, in any case. A name the host does not have, or a database whose configuration is wrong, is error 5, which says which. It connects to nothing.|
|`Database.Provider`|`Property Get ... As String`|`PostgreSQL`.|
|`Database.Execute`|`(Sql As String, [Parameters As Object]) As Rows`|Opens a connection, runs the text ([§11.2](#112-sql-text)) with the values of its names ([§11.3](#113-parameters)), reads every row and closes.|
|`Rows.Count`|`Property Get ... As Long`|How many rows there are.|
|`Rows.Affected`|`Property Get ... As Long`|How many rows the command changed; 0 for one that changed none.|
|`Rows.Item`|`(Index As Long) As Row`|The row at the index, 1 to `Count`; error 9 otherwise. The default member: `found(i)`.|
|`Row.Item`|`(Column As String) As Variant`|The value of the column of that name, in any case, the first column of a name; error 5 when there is none. The default member: `found(i)("version")`.|

---
## 11.2 SQL Text

`Sql` is meant to be a constant expression (MS-VBAL §5.6.16.1): literals, `Const`s, enum members, and operators over them. The editor reports RDC11056, a
warning, for any other argument. A late-bound call is not reported, and nothing refuses a call at compile time or at run time.

> [!WARNING]
> Text put together from a value of the program or of a request can change what the statement does. Keep the SQL constant, and give the values as
> [parameters](#113-parameters).

Each `Execute` takes a connection from the database's pool, so a command cannot count on what an earlier one set on its own: a `SET`, an open `BEGIN`
or a temporary table.

What a command leaves on its connection is undone before that connection's next command. Until then, or until the pool closes the idle connection, an
advisory lock stays held against every other connection. Take one with `pg_advisory_xact_lock`, which the end of the command releases.

The text is sent with no `BEGIN`, and as it is, except that each name of a parameter becomes its number. PostgreSQL's own rule decides what one command of
several statements keeps. A text of several statements uses no parameter, and may return one result set at most: a second one is `dataCommandFailed`.
The error of a later statement is the command's error.

---
## 11.3 Parameters

The SQL names each value it needs, `@Name`, and `Parameters` is an object that has the values: a `Scripting.Dictionary` by its keys, or an object of a class
of the project by its public variables and its `Property Get`s, as [§8.4](rdweb.8.0.json-values.md#84-objects) reads them. A value travels beside the text
and is never put in it.

```vba
Private Const SqlFind As String = _
    "SELECT version, published_on FROM release WHERE version = @Version"
Private Const SqlRename As String = _
    "UPDATE release SET version = @NewVersion WHERE id = @Id"

Public Function Find(ByVal version As String) As RDWeb.Rows
    Dim values As Object
    Set values = CreateObject("Scripting.Dictionary")
    values("Version") = version
    Set Find = RDWeb.Databases.Item("site").Execute(SqlFind, values)
End Function

Public Function Rename(ByVal id As Long, ByVal newVersion As String) As Boolean
    Dim values As Object
    Set values = CreateObject("Scripting.Dictionary")
    values("Id") = id
    values("NewVersion") = newVersion
    Rename = RDWeb.Databases.Item("site").Execute(SqlRename, values).Affected > 0
End Function
```

> [!WARNING]
> A parameter carries a value. It makes no text safe that isn't constant: SQL put together at run time can still be changed by what is joined into it.

### Names

- A name is a letter or `_`, then letters, digits and `_`, accented letters included. Case does not matter, and a name used twice is one value.
- A member or a key that the SQL does not name is ignored. A request's body can be given whole: it never reaches a column that the SQL does not write.
- An `@` inside a string, a quoted identifier, a dollar-quoted text or a comment is a part of it. A `:name` is never a parameter.
- An `@` directly before a name is a parameter. Put a space between an operator and it, as in `ids <@ tags` and `n < @Max`. An `@Name` directly after `<`,
  `^`, `&`, `|`, `#`, `~`, `!`, `?`, `@` or a backtick, as in `<@Max`, is error 5; after `||` it is read.

PostgreSQL also has an operator `@`, the absolute value. A name with no value is therefore refused, and nothing is sent: `WHERE id = @id` would otherwise
be `id = abs(id)`, which is true of every `id` of 0 or more.

### An owner's id

A value that says who the user is comes from the request's user, never from its body: anyone can write any id in a body. This controller writes the notes
of the signed-in user. `Note` is a class of the project with `Public Title As String` and `Public Body As String`, and `oid` is one of the types that the
scheme's `Claims` lists ([§7.4](rdweb.7.0.hosting.md#74-authentication)).

```vba
'@Controller("api/notes")
'@Authorize
Option Explicit

Private Const SqlAddNote As String = _
    "INSERT INTO note (owner_id, title, body) VALUES (@OwnerId, @Title, @Body) RETURNING id"

'@HttpPost
Public Function Add(ByVal draft As Note, ByVal request As RDWeb.RequestContext) As RDWeb.Result
    Dim owner As String
    owner = request.User.Claim("oid")
    If Len(owner) = 0 Then
        Set Add = RDWeb.Results.Forbid()
        Exit Function
    End If

    Dim values As Object
    Set values = CreateObject("Scripting.Dictionary")
    values("OwnerId") = owner
    values("Title") = draft.Title
    values("Body") = draft.Body

    Dim added As RDWeb.Rows
    Set added = RDWeb.Databases.Item("site").Execute(SqlAddNote, values)
    Set Add = RDWeb.Results.Created("/api/notes/" & added(1)("id"), draft)
End Function
```

`Claim` gives an empty string for a claim the user does not have, which would make one owner of every such user: the action refuses it.
`Execute(SqlAddNote, draft)` would be error 449, since a `Note` has no `OwnerId`; with one, the owner would be whoever the body says.

### Values

|RD-VBA value|Sent as|In a place of another type|
|---|---|---|
|`Byte`, `Integer`|`smallint`|The server converts it to another number. Compared with a text, it needs a cast: `@Id::text`.|
|`Long`|`integer`|The same.|
|`LongLong`, `LongPtr`|`bigint`|The same.|
|`Currency`, `Decimal`|`numeric`, every digit|An integer column rounds it.|
|`Single`, `Double`|`real`, `double precision`|A `numeric` column takes it, but a comparison with one is made in `double precision`: prefer `Currency` or `Decimal`.|
|`Boolean`|`boolean`|A number column refuses it.|
|`String`|Text with no type|The server reads it as it reads a quoted literal: a number, a `uuid`, a date, `json`. An empty string is not `NULL`: write `NULLIF(@Notes, '')`.|
|`Date`|`timestamp with time zone`, its digits as UTC|A `timestamp`, a `date` or a `time` column takes the same digits. Compared with a `time`, it needs a cast: `@At::time`.|
|`Byte()`|`bytea`|A text column stores its hexadecimal form, `\x01ff`. Any other type refuses it.|
|`Null`, `Empty`, `Nothing`|`NULL`|`= NULL` is true of no row: write `IS NOT DISTINCT FROM @Name`.|

- `@Name IS NULL` alone gives the server no type for the name: write `@Name::text IS NULL`. A name used as two types needs a cast as well.
- A list is not a value, and neither is an object. For a `json` or `jsonb` column, give the text of `JsonValue.Serialize`.
- A `timestamp` read into a `Date` can lose its microseconds, so it may not find its row again: use the row's key.

### Text beside an `@`

SQL that has an `@` anywhere is read to find its names. What the server could read in two ways is error 5; SQL without an `@` is not read, and none of this
applies to it.

|Written|Instead|
|---|---|
|`LIKE @P ESCAPE '\'`, or a single backslash directly before a quote|`LIKE @P ESCAPE E'\\'`|
|`E'it\'s'`|`'it''s'`|
|`'C:\'`|`E'C:\\'`|
|`$1`, `@1`|`@Name`|
|`n <@Max`|`n < @Max`|

A string, a quoted identifier, a dollar quote or a comment that never closes is error 5 too.

SQL that uses a parameter is one statement: the server refuses a second one. To write to two tables with one command, use
`WITH ... INSERT ... RETURNING`.

### Calls that are not sent

Each of these is raised before a connection is opened. The verbose text of the library's own errors says which parameter it is, or what is wrong with the
SQL, and never gives a value.

|Error|Raised when|
|---|---|
|449|The SQL uses a name, and `Parameters` does not have it, or is left out or `Nothing`.|
|457|A name of the SQL is two keys of a `Dictionary`, which differ only by case.|
|13|The value of a name is an object or an array other than a `Byte()`, or `Parameters` is a `Collection`.|
|5|The SQL cannot be read for certain, or it has a null character or half of a surrogate pair.|
|`dataInvalidValue`|The `String` value of a name has a null character or half of a surrogate pair ([§11.6](#116-errors)).|
|The error of `JsonValue.Serialize`|A member or an item has no JSON value, such as a UDT, or a key of a `Dictionary` is not a `String`: error 13. One that the SQL does not name counts too.|
|A `Property Get`'s own error|One of the object's `Property Get`s raised it: each of them runs.|

---
## 11.4 Values

A column's value is read by its type.

|PostgreSQL type|RD-VBA value|
|---|---|
|`boolean`|`Boolean`|
|`smallint`, `integer`, `bigint`|`Integer`, `Long`, `LongLong`|
|`real`, `double precision`|`Single`, `Double`|
|`numeric`, `money`|`Decimal`. A `numeric` of `NaN`, or of more than 28 digits, is error 6.|
|`text`, `character varying`, `character`, `uuid`, `name`, `xml`, `citext`, an enumerated type|`String`|
|`bytea`|`Byte()`|
|`date`|`Date` at midnight. The date `infinity` reads as 31 December 9999; `-infinity` and a year before 100 are error 6.|
|`time`|`Date` on day 0.|
|`timestamp`, `timestamp with time zone`|`Date`, in UTC for a type with a time zone. `infinity`, `-infinity` and a year before 100 are error 6.|
|`json`, `jsonb`|The value of the JSON text ([§11.5](#115-json-columns)).|
|`void`|`Null`|
|`NULL`|`Null`|
|Any other type, such as `interval`, `time with time zone`, an array, a range or a network type|Error 13, which names the column and its type.|

---
## 11.5 JSON Columns

A `json` or `jsonb` column reads as `JsonValue.Deserialize` reads the same text ([§8.5](rdweb.8.0.json-values.md#85-the-rdjson-library)): an object as a
`Scripting.Dictionary`, an array as a `Variant()`, a string or a number at the top level as that value.

- A JSON `null` and an SQL `NULL` both read as `Null`, and cannot be told apart.
- A number with more digits than a `Double` holds reads as the nearest `Double`, with no error. Select it as text (`col ->> 'n'`) or as `numeric` to keep
  its digits.
- A number past the range of a `Double` is error 13.

---
## 11.6 Errors

A command that fails raises an error of RDWeb's enumeration `DataError`: code compares `Err.Number` with its member. `Err.Source` is `RDWeb`, and
`Err.Description` is the member's description, in English or in French. The error's verbose text names the database and, for a command the server
refused, its SQLSTATE, the name of the most common ones, and the constraint and the column the server gives. The server's own message is added only for a
mistake the server finds by reading the SQL, such as an unknown column, with the parameters by their names: any other message can quote a value.

The editor shows the verbose text of an error the program does not handle. RDWeb's host logs that text in one case only, whether or not the program handles
the error: when a database cannot be reached, it logs a warning with the database's name and the SQLSTATE or the type of the failure. An error the program
does not handle is a `500`, logged with its number. The response has `Err.Description` and the number in the Development environment only
([§5.2](rdweb.5.0.responses.md#52-run-time-errors)), and never the server's message.

|Member|`Err.Number`|Raised when|
|---|---|---|
|`dataUnavailable`|-2147217503|The server cannot be reached or refuses the connection, or the connection is lost.|
|`dataTimeout`|-2147217502|The command's timeout elapsed, or a lock was not available in time.|
|`dataCommandFailed`|-2147217501|The server refused the command for any other reason.|
|`dataTooManyRows`|-2147217500|The command returned more than `MaxRows` rows.|
|`dataUniqueViolation`|-2147217499|A row with the key already exists.|
|`dataForeignKeyViolation`|-2147217498|The command refers to a row that does not exist, or removes one that others refer to.|
|`dataConstraintViolation`|-2147217497|A value breaks a check, `NOT NULL` or exclusion constraint.|
|`dataConflict`|-2147217496|The command conflicted with another, or was chosen in a deadlock: run it again.|
|`dataInvalidValue`|-2147217495|A value does not fit where the command uses it: text that is not a number, a `uuid` or a date, a number out of range, a text too long, a negative `LIMIT` or `OFFSET`.|

```vba
On Error Resume Next
Set found = db.Execute(SqlInsertDefaultRow)
If Err.Number = DataError.dataUniqueViolation Then
    ' the row is already there
End If
```

A command that writes and returns rows may have been kept when `Execute` raises error 6, error 13 for a column, `dataTooManyRows`, or
`dataCommandFailed` for a second result set.

`dataUnavailable` can come after the command was sent, when the connection is lost: what it wrote may have been kept. The library never sends a command
twice.

---
## 11.7 Host Options

Each database is a section of the host's configuration, `RDWeb:Data:<Name>`.

|Key|Default|Valid values|Meaning|
|---|---|---|---|
|`Provider`|None.|`PostgreSQL`|The server.|
|`ConnectionString`|None.|A connection string of [Npgsql](https://www.npgsql.org/doc/connection-string-parameters.html) with a `Host`.|How the server is reached.|
|`MaxRows`|`10000`|`1` or more.|The most rows a command may return. It does not limit their size in bytes.|

```
RDWeb__Data__site__Provider=PostgreSQL
RDWeb__Data__site__ConnectionString=Host=/var/run/postgresql;Database=site;Username=site
```

Without a `Password` in the connection string, Npgsql takes one from the `PGPASSWORD` environment variable or from a password file (the `Passfile` key,
the `PGPASSFILE` variable, or the user's default file).

The host does not start when a database's `Provider` or `ConnectionString` is missing, or a value is not valid. The message names the database and the key,
never its value. The host starts when a server is down: nothing connects until `Execute`.

The library sets `Timezone=UTC`, `Include Error Detail=false`, `Log Parameters=false`, `Persist Security Info=false`, `Enlist=false` and
the UTF-8 encoding (`Encoding`, `Client Encoding`), whatever the connection string says, and `Application Name=RDWeb` unless the string gives one. The
command's time limit is the string's `Command Timeout`, 30 seconds unless given. TLS is required only when the string asks for it (`SSL Mode`).

The pool keeps connections open between commands. After the server restarts, the first command on such a connection raises `dataUnavailable`. The pool
then drops the others, and the next command opens a new one. `Keepalive=10` in the connection string finds closed connections within ten seconds, for one
small message on each idle connection at that interval.

> [!NOTE]
> **Not implemented.** A program built as an executable has no databases: `Databases.Item` raises error 5.

For F5 in the editor, set the keys as environment variables before the editor starts: the environment host does not read the project's
`appsettings.json`.

> [!IMPORTANT]
> RD-VBA code can read the connection string, with `Configuration.Item` or `Environ`, and `PGPASSWORD` with `Environ`, since it is the site owner's own
> code. Prefer peer authentication over a local socket, which has no
> password. Give the site's database role only the verbs it needs, table by table, and never let it own the tables:
> the role is what stops a statement such as `COPY ... TO PROGRAM`.

PostgreSQL's own log can hold the values of parameters: `log_statement` and `log_min_duration_statement` write them with the statement, unless the server
sets `log_parameter_max_length = 0`.

A machine waits while its command runs: with `MaxMachines` machines, that many slow commands make every other request wait. A short `Command Timeout`
keeps the others served.

---
## 11.8 Execution Policy and the Run's End

`Database.Execute` is in the execution policy's `Network` category, a local socket included. Every other member of `Databases`, `Database`, `Rows` and
`Row` is in the `Workspace` category. The policy decides each `Execute` before anything is sent ([§7.2](rdweb.7.0.hosting.md#execution-policy)).

|`Network` rule|`Database.Execute`|
|---|---|
|`Allow` (the default)|Runs the command.|
|`Block`|Run-time error 70, *Permission denied*, which the program can handle. Nothing is sent.|
|`Halt`|The program stops, whatever error handler it has. Nothing is sent.|

A command that runs ends when the run does: at the request's deadline, when its client aborts it, or at a break. The call then raises error 18, *User
interrupt occurred*, and asks for a break, so that no error handler runs and the program stops.

---
## Implementation

|Type or member|Role|
|---|---|
|`RDWebDataOptions`|The databases of `RDWeb:Data`.|
|`RDWebDatabases`, `RDWebDatabase`|A factory's databases: each makes its data source at its first command, and `Execute` runs one.|
|`RDWebDataProvider`|What differs between database servers: the connection string's forced settings, the errors, the column types, and how names and values are sent.|
|`RDWebSqlText`|Finds the names in the SQL, and refuses a text that cannot be read for certain.|
|`RDWebLibraryFactory`|Makes the library's provider in each session, over the factory's databases, and disposes them with it.|
|`RDWebCallProvider`|Runs the calls of `Databases`, `Database`, `Rows` and `Row`.|
|`RDWebHostApplication.DataSection`|The section the host reads the databases from, for each application.|

## Tests

|Rule|Test|
|---|---|
|Every member of the module and its classes is answered|`RDWebCallProviderTests.ACommand_RunAndReadThroughTheLibrary_GivesItsRows_ThroughEveryMemberOfTheDatabaseClasses`|
|A database that cannot be given is error 5|`RDWebCallProviderTests.ADatabaseThatCannotBeGiven_IsError5_SayingWhich`|
|A row out of range is error 9, an unknown column error 5|`RDWebCallProviderTests.ARowOutOfRange_IsError9_AndAColumnTheRowsDoNotHave_IsError5`|
|A failed command is its `DataError`, from `RDWeb`|`RDWebCallProviderTests.AFailedCommand_IsItsDataErrorsNumber_AtTheCall_AndNoBreak`|
|A column or a value that is not read is error 13 or 6|`RDWebCallProviderTests.AColumnOrAValueThatIsNotRead_IsItsError_NamingTheColumn`|
|`Parameters` is an optional object, by value|`RDWebCallProviderTests.TheParameters_AreAnOptionalObjectByValue_AfterTheSql_AndNeedNotBeConstant`|
|Each name is given its value, and a member the SQL does not name is ignored|`RDWebCallProviderTests.TheParameters_GiveEachNameOfTheSqlItsValue`|
|`Parameters` left out, or `Nothing`, gives no value|`RDWebCallProviderTests.ParametersLeftOut_OrNothing_AreNoValues_SoTheSqlRunsOnlyWhenItUsesNoName`|
|An error of reading the parameters is the call's, unchanged|`RDWebCallProviderTests.TheErrorOfReadingTheParameters_IsTheCallsError_Unchanged_AndNothingConnects`|
|A call that is not sent says what is wrong, without a value|`RDWebCallProviderTests.ACallThatIsNotSent_IsItsError_SayingWhatIsWrong_WithoutAValue`, `RDWebDatabaseTests`|
|Where an `@` is a name, and the texts that are refused|`RDWebSqlTextTests`|
|Each SQLSTATE is its error, and each type its value, read and sent|`RDWebDataProviderTests`|
|Rows, several statements, `MaxRows` and the connection's closing|`RDWebDatabaseTests`|
|The run's cancellation ends a command as a break; after an acknowledged break the next is answered|`RDWebCallProviderTests.TheRunsCancellation_EndsACommand_AsABreakAtTheCall_AndOnceTheBreakIsAcknowledgedTheNextCommandIsAnswered`|
|`Execute` is `Network`, every other member `Workspace`|`RDWebCallProviderTests.HttpClientSendAndDatabaseExecute_AreInTheNetworkCategory_AndEveryOtherMemberInTheWorkspace`|
|A visitor never gets the server's message|`RDWebCallProviderTests.AFailedCommandTheProgramDoesNotHandle_NeverGivesAVisitorTheServersMessage`|
|`Sql` is a constant parameter, `Rows` and `Row` have a default member|`RDWebCallProviderTests.TheSqlIsAConstantOnlyParameter_AndRowsAndRowHaveADefaultMember`|
|`DataError` is the library's, with a description in English and French|`RDWebCallProviderTests.TheDataErrorEnumeration_IsTheEngines_WithADescriptionInEachLanguage`|
|The databases are read from their section, and each application has its own|`RDWebHostApplicationTests.TheDatabases_AreReadFromTheirSection_AndEachApplicationHasItsOwn`|
|A wrong key stops the host, without the connection string|`RDWebHostApplicationTests.ADatabaseWithAWrongKey_FailsTheHostsStart_NamingIt_WithoutTheConnectionString`|
|A server that is down does not stop the host|`RDWebHostApplicationTests.ADatabaseWhoseServerIsNotThere_DoesNotKeepTheHostFromStarting`|
|An environment host's factory has the databases, and a wrong key does not stop it|`RDWebLibraryFactoryTests`|

These tests run on a PostgreSQL server, which the environment variable `RDWEB_TEST_POSTGRESQL` names by its connection string:

|Rule|Test|
|---|---|
|Each type is read as the table says, and any other is error 13|`RDWebDatabaseIntegrationTests.EachType_IsReadAsItsValue`, `RDWebDatabaseEndToEndTests.ADateOrTimestampBeforeTheYear100_OrMinusInfinity_IsError6`, `RDWebDatabaseIntegrationTests.AValueOutOfRange_IsError6_AndAColumnOfAnyOtherType_IsError13_NamingTheColumnAndItsType`, `RDWebDatabaseEndToEndTests.EachTypeOfColumn_IsReadAsRDVBAsValue`|
|Each value is sent as its type|`RDWebDatabaseIntegrationTests.EachValue_IsSentAsItsType_AndComesBackEqual`, `RDWebDatabaseEndToEndTests.EachValueOfRDVBA_IsSentAsItsType_AndReadBack`|
|A value in a place of another type, and `NULL`|`RDWebDatabaseIntegrationTests.AValue_InAPlaceOfAnotherType_IsConvertedOrRefusedByTheServer`, `RDWebDatabaseIntegrationTests.Null_IsStoredByAColumnOfAnyType_AndIsEqualToNoRow`|
|A `Date` keeps its digits, whatever the machine's time zone|`RDWebDatabaseEndToEndTests.ADate_IsStoredWithItsOwnDigits_FromAMachineThatIsNotInUtc`|
|A name with no value is not sent, and a text is never read as SQL|`RDWebDatabaseIntegrationTests.ANameWithNoValue_IsNotSent_AndATextIsStoredAsItIs_WhateverSqlItHas`|
|The names are found where the server finds them|`RDWebDatabaseIntegrationTests.TheNames_AreFoundWhereTheServerFindsThem_WhateverItsSettingForStrings`|
|Several statements, and the rows a command changed|`RDWebDatabaseIntegrationTests.SeveralStatements_MayReturnOneResultSet_AndUseNoParameter`, `RDWebDatabaseIntegrationTests.Affected_IsTheNumberOfRowsTheCommandChanged`|
|Each failure is its `DataError`, and its verbose text has no value|`RDWebDatabaseIntegrationTests.AnErrorTheServerRaisesForAValue_IsItsDataError_AndItsVerboseTextHasNoValue`, `RDWebDatabaseIntegrationTests.AMistakeInTheSql_IsToldInTheServersWords_WithTheParametersByTheirNames`, `RDWebDatabaseIntegrationTests.ARoleWithoutTheRight_IsRefusedAsAFailedCommand_WithoutTheServersMessage`|
|A timeout, a lock, and a server that is not there|`RDWebDatabaseIntegrationTests.ACommandPastItsTimeLimit_AndALockThatIsHeld_AreTimeouts`, `RDWebDatabaseIntegrationTests.AServerThatCannotBeReached_OrLeaves_IsUnavailable_AndIsNamedByNoText`|
|`MaxRows`, and the settings the library makes|`RDWebDatabaseIntegrationTests.MoreRowsThanMaxRows_IsAnError_AndTheRestIsNotRead`, `RDWebDatabaseIntegrationTests.TheLibrarysSettings_WinOverTheConnectionStrings_ItsOptionsIncluded`|
|Connections the server ended while idle cost one command|`RDWebDatabaseIntegrationTests.ConnectionsTheServerEndedWhileIdle_CostOneCommand_WhichIsNotSentAgain`|
|Commands that run at the same time each have their own values and rows|`RDWebDatabaseIntegrationTests.TwoCommandsAtTheSameTime_HaveEachItsOwnValuesAndRows`|
|What a command leaves on its connection|`RDWebDatabaseIntegrationTests.WhatACommandLeavesInItsSession_IsGoneForTheNext_AndALockIsHeldUntilThen`|
|The examples of this page|`RDWebDatabaseEndToEndTests.TheExamplesOfThePage_Run`, `RDWebDatabaseEndToEndTests.ANote_IsTheSignedInUsers_WhateverItsBodySays_AndAUserWithNoIdHasNone`|
|A call that is not sent changes nothing, and arguments can be named|`RDWebDatabaseEndToEndTests.ACallThatIsNotSent_IsItsError_AndNoRowChanges`|
|The policy decides each way to call `Execute`|`RDWebDatabaseEndToEndTests.ThePolicysNetworkRule_DecidesEachWayToCallExecute`|
|The run's end ends the command on the server|`RDWebDatabaseIntegrationTests.TheRunsCancellation_EndsTheCommandOnTheServer`, `RDWebDatabaseEndToEndTests.TheRunsEnd_EndsItsCommandOnTheServer_AsABreak_AndTheMachineServesTheNextRequest`|
|An unhandled error's response has its number in Development only, and never the value or the server|`RDWebDatabaseEndToEndTests.AnErrorTheProgramDoesNotHandle_TellsItsNumberInDevelopmentOnly_AndNeverTheValueNorTheServer`|

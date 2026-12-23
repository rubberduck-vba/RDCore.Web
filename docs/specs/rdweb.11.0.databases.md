# 11.0 Databases

> [!IMPORTANT]
> The database library isn't released yet, and parameters come first: `Execute` takes SQL text alone, with no place for a value of the program.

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
|`Database.Execute`|`(Sql As String) As Rows`|Opens a connection, runs the text, reads every row and closes ([§11.2](#112-sql-text)).|
|`Rows.Count`|`Property Get ... As Long`|How many rows there are.|
|`Rows.Affected`|`Property Get ... As Long`|How many rows the command changed; 0 for one that changed none.|
|`Rows.Item`|`(Index As Long) As Row`|The row at the index, 1 to `Count`; error 9 otherwise. The default member: `found(i)`.|
|`Row.Item`|`(Column As String) As Variant`|The value of the column of that name, in any case, the first column of a name; error 5 when there is none. The default member: `found(i)("version")`.|

---
## 11.2 SQL Text

`Sql` is meant to be a constant expression (MS-VBAL §5.6.16.1): literals, `Const`s, enum members, and operators over them. The editor reports RDC11056, a
warning, for any other argument. A late-bound call is not reported, and nothing refuses a call at compile time or at run time.

> [!WARNING]
> Text put together from a value of the program or of a request can change what the statement does. Keep the SQL constant.

Each `Execute` takes a connection from the database's pool, so a command cannot count on what an earlier one set on its own: a `SET`, an open `BEGIN`
or a temporary table.

The text is sent as it is, with no `BEGIN`: PostgreSQL's own rule decides what one command of several statements keeps. A text of several statements may
return one result set at most: a second one is `dataCommandFailed`. The error of a later statement is the command's error.

---
## 11.3 Values

A column's value is read by its type.

|PostgreSQL type|RD-VBA value|
|---|---|
|`boolean`|`Boolean`|
|`smallint`, `integer`, `bigint`|`Integer`, `Long`, `LongLong`|
|`real`, `double precision`|`Single`, `Double`|
|`numeric`, `money`|`Decimal`. A `numeric` of `NaN`, or of more than 28 digits, is error 6.|
|`text`, `character varying`, `character`, `uuid`, `name`, `xml`, `citext`|`String`|
|`bytea`|`Byte()`|
|`date`|`Date` at midnight. The date `infinity` reads as 31 December 9999.|
|`time`|`Date` on day 0.|
|`timestamp`, `timestamp with time zone`|`Date`, in UTC for a type with a time zone. `infinity`, `-infinity` and a year before 100 are error 6.|
|`json`, `jsonb`|The value of the JSON text ([§11.4](#114-json-columns)).|
|`void`|`Null`|
|`NULL`|`Null`|
|Any other type, such as `interval`, `time with time zone`, an array, a range or a network type|Error 13, which names the column and its type.|

---
## 11.4 JSON Columns

A `json` or `jsonb` column reads as `JsonValue.Deserialize` reads the same text ([§8.5](rdweb.8.0.json-values.md#85-the-rdjson-library)): an object as a
`Scripting.Dictionary`, an array as a `Variant()`, a string or a number at the top level as that value.

- A JSON `null` and an SQL `NULL` both read as `Null`, and cannot be told apart.
- A number with more digits than a `Double` holds reads as the nearest `Double`, with no error. Select it as text (`col ->> 'n'`) or as `numeric` to keep
  its digits.
- A number past the range of a `Double` is error 13.

---
## 11.5 Errors

A command that fails raises an error of RDWeb's enumeration `DataError`: code compares `Err.Number` with its member. `Err.Source` is `RDWeb`, and
`Err.Description` is the member's description, in English or in French. The error's verbose text names the database and, for a command the server
refused, its SQLSTATE, constraint and primary message, which can quote a value. The editor shows it for an error the program does not handle.
RDWeb's host does not log it: it logs a
warning only when a database cannot be reached, with the database's name and the SQLSTATE or the type of the failure. For an error the program does not
handle, a visitor of the host's endpoints gets `Err.Description` and the number, never the server's message.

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

```vba
On Error Resume Next
Set found = db.Execute(SqlInsertDefaultRow)
If Err.Number = DataError.dataUniqueViolation Then
    ' the row is already there
End If
```

A command that writes and returns rows may have been kept when `Execute` raises error 6, error 13 or `dataTooManyRows`, or `dataCommandFailed` for a
second result set.

---
## 11.6 Host Options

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

The library sets `Timezone=UTC`, `Include Error Detail=false`, `Log Parameters=false`, `Persist Security Info=false` and `Enlist=false`, whatever the
connection string says, and `Application Name=RDWeb` unless the string gives one. The command's time limit is the string's `Command Timeout`, 30 seconds
unless given. TLS is required only when the string asks for it (`SSL Mode`).

> [!NOTE]
> **Not implemented.** A program built as an executable has no databases: `Databases.Item` raises error 5.

For F5 in the editor, set the keys as environment variables before the editor starts: the environment host does not read the project's
`appsettings.json`.

> [!IMPORTANT]
> RD-VBA code can read the connection string, with `Configuration.Item` or `Environ`, and `PGPASSWORD` with `Environ`, since it is the site owner's own
> code. Prefer peer authentication over a local socket, which has no
> password. Give the site's database role only the verbs it needs, table by table, and never let it own the tables:
> the role is what stops a statement such as `COPY ... TO PROGRAM`.

A machine waits while its command runs: with `MaxMachines` machines, that many slow commands make every other request wait. A short `Command Timeout`
keeps the others served.

---
## 11.7 Execution Policy and the Run's End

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
|`RDWebDataProvider`|What differs between database servers: the connection string's forced settings, the errors and the column types.|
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
|Each SQLSTATE is its error, and each type its value|`RDWebDataProviderTests`|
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

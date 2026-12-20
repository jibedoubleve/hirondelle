# Hirondelle

Light migration tool for SQLite.

Hirondelle applies the SQL scripts embedded in your assembly to a SQLite database, in version order, one transaction per script. Applied scripts are recorded in a journal table, so each script runs only once, and a script modified after it was applied is detected.

- No configuration: put `.sql` files in a `Migrations` folder, they are embedded at build time.
- Safe: every script runs in its own transaction; the migration is validated against the journal before anything is executed.
- Concurrent-safe: two applications migrating the same database at the same time cannot corrupt it.

## Installation

```shell
dotnet add package Hirondelle
```

Hirondelle targets .NET 10. It works with any ADO.NET SQLite provider and does not depend on one: your application brings its own, for example:

- [Microsoft.Data.Sqlite](https://www.nuget.org/packages/Microsoft.Data.Sqlite) (`SqliteConnection`);
- [System.Data.SQLite](https://www.nuget.org/packages/System.Data.SQLite) (`SQLiteConnection`).

A connection to another database engine is rejected with a `MigrationException`.

### Command line tool

Hirondelle is also available as a .NET tool, to create a database without writing any code:

```shell
dotnet tool install --global Hirondelle.Cli
```

It installs the `hir` command:

```shell
hir create --scripts ./Migrations --output ./app.db
```

| Option              | Description                                                         |
|---------------------|---------------------------------------------------------------------|
| `-s`, `--scripts`   | Directory that contains the SQL scripts to run.                     |
| `-o`, `--output`    | Path of the database file to create.                                |
| `--overwrite`       | Replace the output file if it already exists.                       |
| `-v`, `--verbose`   | Show the stack trace on error.                                      |

The scripts follow the same naming and ordering rules as embedded scripts (see [Script names](#script-names)). If a script fails, the new database is deleted, and the previous file is put back when `--overwrite` was used.

## Quick start

**1. Add your scripts** in a `Migrations` folder at the root of your project:

```
MyApp/
├── MyApp.csproj
└── Migrations/
    ├── 1.0.0_create_tables.sql
    ├── 1.1.0_add_users.sql
    └── 1.1.0.1_seed_users.sql
```

Nothing to add to the `.csproj`: the package embeds every `.sql` file of this folder (and of its subfolders) as a resource of your assembly.

**2. Register Hirondelle** in the dependency injection container. It needs the logging services:

```csharp
using Hirondelle;

services.AddLogging()
        .AddHirondelle();
```

**3. Run the migration** at startup, with the assembly that contains the scripts:

```csharp
using Microsoft.Data.Sqlite;

var migrator = provider.GetRequiredService<IMigrator>();

using var connection = new SqliteConnection("Data Source=app.db");
var applied = migrator.Migrate(connection, typeof(Program).Assembly);
```

`Migrate` opens the connection if it is closed, applies the pending scripts and returns the file names of the scripts applied by this call (empty when the database is up to date).

With System.Data.SQLite, use `new SQLiteConnection("Data Source=app.db")` instead: the rest is the same.

## Script names

A script name is a version, an optional name, and the `.sql` extension:

```
<version>[_<name>].sql
<version>[-<name>].sql
```

| Name                       | Version   |
|----------------------------|-----------|
| `1.0.0_create_tables.sql`  | 1.0.0     |
| `1.1.0-add-users.sql`      | 1.1.0     |
| `1.1.0.1_seed_users.sql`   | 1.1.0.1   |
| `2.0.0.sql`                | 2.0.0     |

- The version has 3 or 4 numbers. `1.0.0` and `1.0.0.0` are the same version.
- The name cannot contain dots or spaces.
- Scripts are applied in **version order**, not in alphabetical order: `1.10.0` comes after `1.9.0`.
- Subfolders are only for organising the scripts: the folder is not part of the script identity, only its file name.

The migration fails before running anything (`MigrationException`) when:

- a script has an invalid name;
- two scripts have the same version;
- the assembly contains no script (see [Troubleshooting](#troubleshooting)).

## Configuration

The embedding is configured with MSBuild properties in your `.csproj`:

```xml
<PropertyGroup>
    <!-- Folder of the scripts, relative to the project. Default: Migrations -->
    <HirondelleFolder>Database\Scripts</HirondelleFolder>

    <!-- false: the scripts are not embedded automatically. Default: true -->
    <HirondelleAutoEmbed>true</HirondelleAutoEmbed>
</PropertyGroup>
```

The scripts are embedded with a logical name starting with `Hirondelle\`, which is the default `prefix` of `Migrate`.

### When the scripts are embedded automatically

The automatic embedding comes from the `build/Hirondelle.targets` file of the package. MSBuild imports it only through a `PackageReference` to Hirondelle (the package ships it in `build/` and `buildTransitive/`).

A `ProjectReference` to `Hirondelle.csproj` (e.g. Hirondelle cloned as a Git submodule) does **not** import it. Either import the file yourself:

```xml
<Import Project="..\hirondelle\src\Hirondelle\build\Hirondelle.targets" />
```

or embed the scripts by hand (see below).

### Embedding the scripts by hand

Without the `.targets` file, or with `HirondelleAutoEmbed` set to `false`, declare the scripts as `EmbeddedResource` items:

```xml
<ItemGroup>
    <EmbeddedResource Include="Migrations\**\*.sql"
                      LogicalName="Hirondelle\%(RecursiveDir)%(Filename)%(Extension)" />
</ItemGroup>
```

- The `LogicalName` must start with `Hirondelle\`, the default `prefix` of `Migrate`. Without it, the resource gets a name built from the namespace of the project (e.g. `MyApp.Migrations.1.0.0_create_tables.sql`) and Hirondelle does not find it.
- Keep `%(RecursiveDir)`: it keeps the subfolders in the logical name, as the automatic embedding does.

With another prefix, pass it to `Migrate` (and to `Baseline`):

```xml
<ItemGroup>
    <EmbeddedResource Include="Sql\**\*.sql"
                      LogicalName="MyScripts\%(RecursiveDir)%(Filename)%(Extension)" />
</ItemGroup>
```

```csharp
migrator.Migrate(connection, typeof(Program).Assembly, prefix: "MyScripts");
```

### Scripts in another project

The scripts do not have to live in the project that runs the migration. A `Scripts` project can hold the `.sql` files and embed them by hand, without referencing Hirondelle:

```
MyApp.Scripts/
├── MyApp.Scripts.csproj
├── ScriptsMarker.cs
└── Migrations/
    └── 1.0.0_create_tables.sql
```

```xml
<!-- MyApp.Scripts.csproj -->
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <TargetFramework>net10.0</TargetFramework>
    </PropertyGroup>
    <ItemGroup>
        <EmbeddedResource Include="Migrations\**\*.sql"
                          LogicalName="Hirondelle\%(RecursiveDir)%(Filename)%(Extension)" />
    </ItemGroup>
</Project>
```

```csharp
// ScriptsMarker.cs: an empty type, only to reach the assembly
namespace MyApp.Scripts;

public sealed class ScriptsMarker;
```

The core project references Hirondelle and the `Scripts` project, and passes the `Scripts` assembly to `Migrate`:

```csharp
migrator.Migrate(connection, typeof(ScriptsMarker).Assembly);
```

### Libraries that use Hirondelle

The `.targets` file is also in `buildTransitive/`: a project that consumes a library using Hirondelle gets it too, and embeds its own `Migrations` folder, if it has one. Where no script must be embedded, turn it off in the consuming project:

```xml
<PropertyGroup>
    <HirondelleAutoEmbed>false</HirondelleAutoEmbed>
</PropertyGroup>
```

### Troubleshooting

`No migration script found in assembly '…' with prefix '…'` (a `MigrationException`) means that the assembly passed to `Migrate` has no `.sql` resource whose name starts with the prefix:

- the wrong assembly is passed (e.g. `typeof(Program).Assembly` while the scripts are in another project);
- the scripts are not embedded (`.targets` not imported, `HirondelleAutoEmbed` set to `false`, wrong `HirondelleFolder`);
- the logical name does not start with the prefix.

To see what is embedded, list the resources of the assembly:

```csharp
foreach (var name in typeof(Program).Assembly.GetManifestResourceNames())
{
    Console.WriteLine(name);
}
```

## How a migration runs

1. Foreign keys are turned off for the whole migration (see [Foreign keys](#foreign-keys)).
2. The journal table `__migration_history` is created if it does not exist.
3. The scripts are validated against the journal (see below). On any error, nothing is executed.
4. Each pending script runs in its own transaction, together with its entry in the journal:
    - on success, the transaction is committed and the next script runs;
    - if the script adds foreign key violations, the transaction is rolled back and the migration stops with a `MigrationIntegrityException`;
    - on any other failure, the transaction is rolled back and the migration stops with the original exception.

   In both failure cases, the scripts applied before stay applied: fix the script and run the migration again.
5. Foreign keys get back their initial value, whatever the outcome.

Hirondelle manages the transactions and the foreign keys itself, so a script must not contain:

- `BEGIN` / `COMMIT` statements: each script already runs in a transaction;
- `PRAGMA foreign_keys`: it has no effect inside a transaction, SQLite ignores it silently.

### The journal

```sql
create table __migration_history (
    script     text primary key,     -- file name of the script
    sha256     text not null,        -- hash of the script content
    content    text not null,        -- content of the script, as applied
    applied_at text not null default(strftime('%Y-%m-%dT%H:%M:%fZ', 'now'))  -- UTC
);
```

### Validation

Before running anything, every script is compared with the journal:

| Script                  | In the journal | Situation                                   | Result                    |
|-------------------------|----------------|---------------------------------------------|---------------------------|
| Present                 | Yes, same hash | Already applied                             | Skipped                   |
| Present                 | No             | Version above the last applied script       | Applied                   |
| Present, modified       | Yes            | Content changed after it was applied        | Error `HashMismatch`       |
| Missing                 | Yes            | Removed after it was applied                | Error `MissingResource`    |
| Present                 | No             | Version below the last applied script       | Error `VersionBelowLatest` |

All the errors are collected and thrown together in a `MigrationValidationException`. Its `Errors` property lists them, each with the script, the kind of error and a message:

```csharp
try
{
    migrator.Migrate(connection, typeof(Program).Assembly);
}
catch (MigrationValidationException ex)
{
    foreach (var error in ex.Errors)
    {
        Console.WriteLine($"{error.Kind}: {error.Script} — {error.Message}");
    }
}
```

The hash is computed after normalising the line endings to `\n` and trimming the leading and trailing white spaces: converting a script from CRLF to LF, or adding a blank line at its end, is not a modification.

### Concurrent migrations

When two migrations run on the same database at the same time (e.g. two instances of an application starting together), one of them wins the race and the other one throws a `MigrationConcurrencyException`:

- on the creation of the journal table, or
- on a script that the other migration applied in the meantime (its `Script` property gives the script name).

The script of the losing migration is rolled back: the database is consistent, and running the migration again completes it.

### Foreign keys

Some schema changes need to rebuild a table: create the new table, copy the rows, drop the old table, rename the new one ([SQLite procedure](https://www.sqlite.org/lang_altertable.html#otheralter)). With foreign keys on, dropping a parent table deletes the rows that reference it through `ON DELETE CASCADE`. A script cannot turn foreign keys off itself, because `PRAGMA foreign_keys` is ignored inside a transaction.

So Hirondelle turns foreign keys off before running the scripts, and gives them back their initial value at the end, on success and on failure. Some providers turn foreign keys on by default (Microsoft.Data.Sqlite does): they stay on after the migration.

With foreign keys off, SQLite no longer rejects a row that references a missing parent. Hirondelle runs `PRAGMA foreign_key_check` before and after each script, in its transaction, and compares the results:

| Violations after the script                  | Result                                           |
|----------------------------------------------|--------------------------------------------------|
| The same as before, or fewer                 | Committed                                        |
| New ones (a row references a missing parent) | Rolled back, error `MigrationIntegrityException` |

A violation is identified by its table, the referenced table, the foreign key columns and their values, not by the position of the row: rebuilding a table does not report its existing violations as new ones. In a `WITHOUT ROWID` table the values cannot be read, so its violations are only counted per foreign key.

Violations already in the database (e.g. rows written while foreign keys were off, which is the SQLite default) do not block the migration: they are logged once, as a warning, before the first pending script.

The `Script` property of `MigrationIntegrityException` gives the script that was rolled back, and `Violations` lists the new violations:

```csharp
try
{
    migrator.Migrate(connection, typeof(Program).Assembly);
}
catch (MigrationIntegrityException ex)
{
    Console.WriteLine($"{ex.Script} was rolled back:");
    foreach (var violation in ex.Violations)
    {
        // e.g. alias_usage(id_alias) = (37) has no match in 'alias'
        Console.WriteLine(violation);
    }
}
```

A foreign key that references a column which is neither a primary key nor unique is an error in the schema: SQLite reports it as `foreign key mismatch`, through the exception of the provider, and the script is rolled back.

### Errors

Every error detected by Hirondelle is a `MigrationException`: invalid scripts, a connection to another database engine, `Baseline` on a database already managed by Hirondelle, and the more specific `MigrationValidationException`, `MigrationIntegrityException` and `MigrationConcurrencyException`, which derive from it. So `catch (MigrationException)` catches them all:

```csharp
try
{
    migrator.Migrate(connection, typeof(Program).Assembly);
}
catch (MigrationException ex)
{
    Console.WriteLine(ex.Message);
}
```

An error in the SQL of a script is not wrapped: it is the exception of the provider (e.g. `SqliteException`).

## Migrating from another tool

An application that moves to Hirondelle usually has databases already migrated by its previous tool, and existing scripts in another format. The steps below come from moving an existing desktop application to Hirondelle.

### Existing databases: baseline them

The journal of an existing database is empty: `Migrate` alone would replay every script on a schema that already has them. `Baseline` records the scripts up to a version as applied, **without executing them**; `Migrate` then only runs the next ones.

```csharp
var assembly = typeof(Program).Assembly;

// The version reached with the previous tool, null when the database is new
// or already managed by Hirondelle (see below).
Version? previous = ReadPreviousToolVersion(connection);

if (previous is not null)
{
    migrator.Baseline(connection, assembly, previous);
}
migrator.Migrate(connection, assembly);
```

- A new database only needs `Migrate`.
- `Baseline` records every script whose version is lower than or equal to the given version (file name, hash, content), in a single transaction, and returns their file names. The version is normalised like the script versions: `0.4` and `0.4.0` are the same.
- A version above the latest script records all the scripts.
- `Baseline` is only allowed on an empty journal: on a database already managed by Hirondelle, it throws a `MigrationException` and records nothing. So `ReadPreviousToolVersion` must return `null` once the database has been baselined.

`ReadPreviousToolVersion` depends on the previous tool: read its journal table, or the `PRAGMA user_version` it maintained. For example, with a tool that stored its version in `user_version` (`4` for version `0.4`):

```csharp
static Version? ReadPreviousToolVersion(IDbConnection connection)
{
    if (connection.State != ConnectionState.Open) { connection.Open(); }

    using var command = connection.CreateCommand();

    // Already managed by Hirondelle: nothing to baseline.
    command.CommandText = "select count(*) from sqlite_master where type = 'table' and name = '__migration_history'";
    if (Convert.ToInt64(command.ExecuteScalar()) > 0) { return null; }

    // New database: nothing to baseline.
    command.CommandText = "pragma user_version";
    var version = Convert.ToInt32(command.ExecuteScalar());
    return version == 0 ? null : new Version(0, version, 0);
}
```

### Script names

Rename the existing scripts to the Hirondelle format (see [Script names](#script-names)): the version has 3 or 4 numbers, e.g. `script-0.4.sql` → `0.4.0.sql`. With `git mv`, the history of each script is kept. In PowerShell, from the project folder:

```powershell
Get-ChildItem Migrations -Filter 'script-*.sql' | ForEach-Object {
    $version = $_.BaseName -replace '^script-', ''
    if (($version.Split('.')).Count -eq 2) { $version = "$version.0" }   # 0.4 → 0.4.0
    git mv $_.FullName (Join-Path $_.DirectoryName "$version.sql")
}
```

A script must not be renamed or modified once it is applied or baselined: the journal holds its file name and hash, and the next migration fails with `MissingResource` or `HashMismatch`. Do the renaming and the clean-up below **before** the first release that uses Hirondelle.

### Transactions

Each script runs in its own transaction (see [How a migration runs](#how-a-migration-runs)): remove the `BEGIN` / `COMMIT` (or `BEGIN TRANSACTION` / `END`) statements from the historical scripts.

### Foreign keys

Historical scripts often rebuild tables in an order that violates referential integrity for a while, or turn foreign keys off with `PRAGMA foreign_keys = off`. That statement has no effect inside the transaction of a script: remove it. Hirondelle turns foreign keys off itself for the whole migration, so the rebuilds work and `ON DELETE CASCADE` does not delete child rows (see [Foreign keys](#foreign-keys)).

Referential integrity is still checked at the end of each script: a script may break it temporarily, but it must leave no new violation behind. A violation created by a script and only fixed by a later one makes the first script fail with a `MigrationIntegrityException`: merge the two scripts, or move the fix into the first one (before the first release with Hirondelle, see above).

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md).

## License

[MIT](LICENSE)

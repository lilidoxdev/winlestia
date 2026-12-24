// SQLite embarqué : au moins la 3.50.2 (CVE-2025-6965, GHSA-2m69-gcr7-jv3q).
using System;
using Microsoft.Data.Sqlite;
using Xunit.Abstractions;
namespace Winlestia.Tests;

public class SqliteVersionTests(ITestOutputHelper output)
{
    [Fact]
    public void EmbeddedSqliteIsPatched()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "select sqlite_version()";
        string version = (string)command.ExecuteScalar()!;
        output.WriteLine("sqlite_version() = " + version);
        Assert.True(Version.Parse(version) >= new Version(3, 50, 2), version);
    }
}

using Microsoft.Data.Sqlite;

namespace LE.SaveEditor.Tests.GameData;

public class SqliteVersionTests
{
    /// <summary>
    /// The native SQLite that Microsoft.Data.Sqlite brings is at least 3.50.2: older builds (SQLitePCLRaw.lib.e_sqlite3
    /// 2.1.11 and earlier) have CVE-2025-6965 (GHSA-2m69-gcr7-jv3q), which NuGet reports as build warning NU1903.
    /// </summary>
    [Fact]
    public void NativeSqlite_IsNotOlderThanCve2025_6965Fix()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        Assert.True(Version.Parse(connection.ServerVersion) >= new Version(3, 50, 2),
            $"SQLite {connection.ServerVersion} is older than 3.50.2 (CVE-2025-6965).");
    }
}

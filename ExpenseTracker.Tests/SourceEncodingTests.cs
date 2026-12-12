using System.Text;

namespace ExpenseTracker.Tests;

public sealed class SourceEncodingTests
{
    /// <summary>
    /// Sources saved in Windows-1251 compile on a Cyrillic Windows machine only; elsewhere every
    /// Ukrainian string turns into U+FFFD. This happened once, so it is checked.
    /// </summary>
    [Fact]
    public void Every_source_file_is_valid_UTF8()
    {
        var root = FindRepositoryRoot();
        var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        var separator = Path.DirectorySeparatorChar;

        var files = Directory
            .EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".cshtml", StringComparison.Ordinal))
            .Where(f => !f.Contains($"{separator}bin{separator}", StringComparison.Ordinal)
                        && !f.Contains($"{separator}obj{separator}", StringComparison.Ordinal))
            .ToList();
        var invalid = files.Where(file =>
        {
            try
            {
                strictUtf8.GetString(File.ReadAllBytes(file));
                return false;
            }
            catch (DecoderFallbackException)
            {
                return true;
            }
        });

        Assert.NotEmpty(files);
        Assert.Empty(invalid.Select(f => Path.GetRelativePath(root, f)));
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ExpenseTracker.sln")))
            {
                return directory.FullName;
            }
        }
        throw new InvalidOperationException("ExpenseTracker.sln not found above " + AppContext.BaseDirectory);
    }
}

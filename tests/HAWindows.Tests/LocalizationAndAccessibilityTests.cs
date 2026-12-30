using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace HAWindows.Tests;

public class LocalizationAndAccessibilityTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HAWindows.slnx")))
            dir = dir.Parent;

        Assert.NotNull(dir);
        return dir!.FullName;
    }

    [Fact]
    public void EnUsResources_HasValidUniqueNonEmptyKeys_AndCoversAllXamlUids()
    {
        var root = FindRepoRoot();
        var reswPath = Path.Combine(root, "src", "HAWindows", "Strings", "en-US", "Resources.resw");
        Assert.True(File.Exists(reswPath));

        var doc = XDocument.Load(reswPath);
        var dataNodes = doc.Root!.Elements("data").ToList();
        Assert.NotEmpty(dataNodes);

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in dataNodes)
        {
            var name = node.Attribute("name")?.Value;
            var value = node.Element("value")?.Value;
            Assert.False(string.IsNullOrWhiteSpace(name), "Found <data> entry with empty name in Resources.resw.");
            Assert.False(string.IsNullOrWhiteSpace(value), $"Resource key '{name}' has an empty value.");
            Assert.True(keys.Add(name!), $"Duplicate resource key '{name}' in en-US/Resources.resw.");
        }

        // Verify every x:Uid in src/HAWindows/**/*.xaml has at least one matching entry in en-US/Resources.resw
        var xamlDir = Path.Combine(root, "src", "HAWindows");
        var xamlFiles = Directory.GetFiles(xamlDir, "*.xaml", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .ToList();

        Assert.NotEmpty(xamlFiles);
        var uidRegex = new Regex(@"x:Uid=""([^""]+)""", RegexOptions.Compiled);
        var missingUids = new List<string>();

        foreach (var file in xamlFiles)
        {
            var content = File.ReadAllText(file);
            foreach (Match m in uidRegex.Matches(content))
            {
                var uid = m.Groups[1].Value;
                var prefix = uid + ".";
                if (!keys.Contains(uid) && !keys.Any(k => k.StartsWith(prefix, StringComparison.Ordinal)))
                {
                    missingUids.Add($"{Path.GetFileName(file)}: {uid}");
                }
            }
        }

        Assert.True(missingUids.Count == 0,
            $"x:Uid entries missing from en-US/Resources.resw: {string.Join(", ", missingUids)}");
    }

    [Fact]
    public void WindowAndViewXaml_AvoidsHardcodedHighContrastBreakingColors()
    {
        var root = FindRepoRoot();
        var xamlDir = Path.Combine(root, "src", "HAWindows");
        var xamlFiles = Directory.GetFiles(xamlDir, "*.xaml", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .ToList();

        var hardcodedBrushRegex = new Regex(
            @"(Foreground|Background|BorderBrush|Fill)=""(#|White|Black|Red|Green|Gray|Orange|Blue)",
            RegexOptions.Compiled);

        var violations = new List<string>();
        foreach (var file in xamlFiles)
        {
            var content = File.ReadAllText(file);
            foreach (Match m in hardcodedBrushRegex.Matches(content))
            {
                violations.Add($"{Path.GetFileName(file)}: {m.Value}");
            }
        }

        Assert.True(violations.Count == 0,
            $"Hardcoded XAML brush colors hurt Windows High Contrast themes: {string.Join(", ", violations)}");
    }

    [Fact]
    public void SettingsWindowPages_AvoidMaxWidthDirectlyOnScrollViewerChild_AndDisableHorizontalScroll()
    {
        var root = FindRepoRoot();
        var viewsDir = Path.Combine(root, "src", "HAWindows", "Views");
        string[] pages =
        [
            "SettingsPage.xaml",
            "SensorsPage.xaml",
            "SensorDetailPage.xaml",
            "NotificationHistoryPage.xaml",
            "QuickControlsPage.xaml",
        ];

        foreach (var page in pages)
        {
            var path = Path.Combine(viewsDir, page);
            Assert.True(File.Exists(path), $"Expected view file '{page}' to exist.");

            var doc = XDocument.Load(path);
            var scrollViewers = doc.Descendants().Where(e => e.Name.LocalName == "ScrollViewer").ToList();
            Assert.NotEmpty(scrollViewers);

            foreach (var sv in scrollViewers)
            {
                Assert.Equal("Disabled", sv.Attribute("HorizontalScrollMode")?.Value);
                Assert.Equal("Disabled", sv.Attribute("HorizontalScrollBarVisibility")?.Value);

                var directChild = sv.Elements().FirstOrDefault(e => !e.Name.LocalName.Contains('.'));
                Assert.NotNull(directChild);
                Assert.Null(directChild!.Attribute("MaxWidth"));
            }
        }
    }
}

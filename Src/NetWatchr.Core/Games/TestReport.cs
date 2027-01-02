using System.Globalization;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace NetWatchr.Core.Games;

/// <summary>What an engine's own report says about a run of tests.</summary>
/// <param name="Result">The engine's own word for the whole run.</param>
/// <param name="Failures">Each failed test's full name, then what it said.</param>
public sealed record TestReport(string Result, int Total, int Passed, int Failed, int Skipped, IReadOnlyList<string> Failures)
{
    /// <summary>
    /// No failure, and where there are tests, at least one that passed. Tests that need a graphics card skip themselves without one, and with
    /// enough of those Unity calls the whole run skipped.
    /// </summary>
    public bool IsGood => Failed == 0 && Failures.Count == 0 && (Total == 0 || Passed > 0)
        && (Result.StartsWith("Passed", StringComparison.Ordinal) || Result.StartsWith("Skipped", StringComparison.Ordinal));

    /// <summary>Unity's results (NUnit's XML), or null when they aren't complete.</summary>
    public static TestReport? Unity(string xml)
    {
        XElement run;
        try
        {
            run = XDocument.Parse(xml).Root!;
        }
        catch (XmlException)
        {
            return null;
        }
        if (run.Name.LocalName != "test-run")
            return null;
        // A fixture whose own setup failed says so itself. One whose tests failed only repeats that.
        List<string> failures = run.Descendants().Where(each => each.Name.LocalName is "test-case" or "test-suite" && Text(each, "result") == "Failed")
            .Select(each => (Name: Text(each, "fullname"), IsTest: each.Name.LocalName == "test-case", Said: each.Element("failure")?.Element("message")?.Value.Trim()))
            .Where(each => each.IsTest || (each.Said is { Length: > 0 } said && !said.StartsWith("One or more child tests had errors", StringComparison.Ordinal)))
            .Select(each => each.Name + "\n" + each.Said).ToList();
        return new TestReport(Text(run, "result"), Number("total"), Number("passed"), Number("failed"), Number("skipped"), failures);

        int Number(string name) => int.TryParse(Text(run, name), NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : 0;

        static string Text(XElement element, string name) => element.Attribute(name)?.Value ?? "";
    }

    /// <summary>Unreal's report (<c>index.json</c>), or null when it isn't complete. Any test that didn't succeed counts as failed.</summary>
    public static TestReport? Unreal(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json.TrimStart('\ufeff'));
            if (!document.RootElement.TryGetProperty("tests", out JsonElement tests) || tests.ValueKind != JsonValueKind.Array)
                return null;
            List<string> failures = [];
            foreach (JsonElement test in tests.EnumerateArray())
            {
                string state = test.GetProperty("state").GetString() ?? "";
                if (state == "Success")
                    continue;
                IEnumerable<string> errors = test.TryGetProperty("entries", out JsonElement entries)
                    ? entries.EnumerateArray().Select(each => each.GetProperty("event")).Where(each => each.GetProperty("type").GetString() == "Error")
                        .Select(each => each.GetProperty("message").GetString() ?? "") : [];
                failures.Add(test.GetProperty("fullTestPath").GetString() + " (" + state + ")\n" + string.Join('\n', errors));
            }
            int total = tests.GetArrayLength();
            return new TestReport(failures.Count == 0 ? "Passed" : "Failed", total, total - failures.Count, failures.Count, 0, failures);
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }
}

using System.Diagnostics;

namespace TlaLink.Tests;

internal static class VeilGraphScaleTests
{
    internal static void RegisterNative(Action<string, Action> test, string root, string work)
    {
        test("Veil native graph interns 1000 and 10000 reachable states", () =>
        {
            string fixtures = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilTrace");
            foreach (int count in new[] { 1000, 10000 })
            {
                string model = Path.Combine(fixtures, $"GraphLine{count}.lean");
                string output = Path.Combine(work, $"graph-line-{count}");
                Stopwatch clock = Stopwatch.StartNew();
                var (_, graph) = VeilBackend.ExportGraph(model, output, 180, new(), null, count);
                clock.Stop();
                CoreTests.Equal(count, graph.States.Count);
                CoreTests.Equal(count, graph.Views!.Count);
                CoreTests.Equal(count - 1, graph.Transitions.Count);
                Console.WriteLine($"  GraphLine{count}: {graph.States.Count} states, " +
                    $"{graph.Transitions.Count} edges in {clock.Elapsed.TotalSeconds:F2}s.");
            }
        });
    }
}

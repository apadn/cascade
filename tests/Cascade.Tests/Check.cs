namespace Cascade.Tests;

/// <summary>Minimal dependency-free assertion runner; the exit code drives CI.</summary>
internal static class Check
{
    public static int Passed { get; private set; }
    public static int Failed { get; private set; }
    private static readonly List<string> Failures = new();

    public static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine($"── {title} ──");
    }

    public static void That(string name, Action body)
    {
        try
        {
            body();
            Passed++;
            Console.WriteLine($"  ok    {name}");
        }
        catch (Exception ex)
        {
            Failed++;
            var line = $"  FAIL  {name} → {ex.GetType().Name}: {ex.Message}";
            Failures.Add(line);
            Console.WriteLine(line);
        }
    }

    public static void True(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what}: 期望 {expected}，实际 {actual}");
    }

    public static void NotNull(object? value, string what)
    {
        if (value is null) throw new InvalidOperationException($"{what} 为 null");
    }

    public static void Throws<T>(Action body, string what) where T : Exception
    {
        try
        {
            body();
        }
        catch (T)
        {
            return;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"{what}: 期望 {typeof(T).Name}，实际 {ex.GetType().Name}");
        }

        throw new InvalidOperationException($"{what}: 没有抛出 {typeof(T).Name}");
    }

    public static int Summary(TimeSpan elapsed)
    {
        Console.WriteLine();
        Console.WriteLine(new string('─', 52));
        Console.WriteLine($"通过 {Passed} · 失败 {Failed} · 用时 {elapsed.TotalSeconds:0.0}s");
        if (Failed > 0)
        {
            Console.WriteLine();
            foreach (var failure in Failures) Console.WriteLine(failure);
        }
        return Failed == 0 ? 0 : 1;
    }
}

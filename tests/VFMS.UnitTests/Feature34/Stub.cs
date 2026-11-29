using System.Reflection;

namespace VFMS.UnitTests.Feature34;

/// <summary>Interface stub: every method returns a configured value or a safe default (empty collections, false, null).</summary>
public class Stub<T> : DispatchProxy where T : class
{
    public Dictionary<string, Func<object?[], object?>> Handlers { get; } = new();
    public List<(string Name, object?[] Args)> Calls { get; } = [];
    public List<object> Added { get; } = [];

    public static (T Proxy, Stub<T> Control) Create()
    {
        var proxy = Create<T, Stub<T>>();
        return (proxy, (Stub<T>)(object)proxy);
    }

    public Stub<T> On(string method, Func<object?[], object?> handler) { Handlers[method] = handler; return this; }
    public Stub<T> Returns(string method, object? value) => On(method, _ => value);
    public int Count(string method) => Calls.Count(c => c.Name == method);

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        var name = method!.Name; args ??= [];
        Calls.Add((name, args));
        if (name == "Add" && args.Length == 1) Added.Add(args[0]!);
        var ret = method.ReturnType;
        object? value = null; var has = false;
        if (Handlers.TryGetValue(name, out var h)) { value = h(args); has = true; }
        if (ret == typeof(void)) return null;
        if (ret == typeof(Task)) return value as Task ?? Task.CompletedTask;
        if (ret.IsGenericType && ret.GetGenericTypeDefinition() == typeof(Task<>))
        {
            if (value is Task) return value;
            var inner = ret.GetGenericArguments()[0];
            var result = has ? value : DefaultFor(inner);
            return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(inner).Invoke(null, [result]);
        }
        return has ? value : DefaultFor(ret);
    }

    public static object? DefaultFor(Type t)
    {
        if (t.IsValueType) return Activator.CreateInstance(t);
        if (t.IsGenericType)
        {
            var def = t.GetGenericTypeDefinition(); var a = t.GetGenericArguments();
            if (def == typeof(IReadOnlyList<>) || def == typeof(IEnumerable<>) || def == typeof(IReadOnlyCollection<>))
                return Array.CreateInstance(a[0], 0);
            if (def == typeof(IReadOnlyDictionary<,>) || def == typeof(Dictionary<,>))
                return Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(a));
            if (def == typeof(List<>)) return Activator.CreateInstance(t);
        }
        return null;
    }
}

public sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

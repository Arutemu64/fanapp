using System.Reflection;
using Xunit;

namespace FanFan.Tests.Architecture;

public sealed class FeatureDependencyTests
{
    [Fact]
    public void FeatureDependenciesAreAcyclic()
    {
        var dependencies = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var type in typeof(Program).Assembly.GetTypes())
        {
            if (FeatureOf(type) is not { } feature)
            {
                continue;
            }

            if (!dependencies.TryGetValue(feature, out var targets))
            {
                targets = new HashSet<string>(StringComparer.Ordinal);
                dependencies.Add(feature, targets);
            }

            targets.UnionWith(InjectedFeatures(type));
            targets.Remove(feature);
        }

        Assert.DoesNotContain("Auth", dependencies["Users"]);
        AssertAcyclic(dependencies);
    }

    private static IEnumerable<string> InjectedFeatures(Type type)
    {
        // Wolverine also injects services through static handler parameters.
        var handlers = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(method => method.Name == "Handle");
        return type.GetConstructors()
            .Cast<MethodBase>()
            .Concat(handlers)
            .SelectMany(method => method.GetParameters())
            .SelectMany(parameter => ReferencedFeatures(parameter.ParameterType));
    }

    private static void AssertAcyclic(Dictionary<string, HashSet<string>> dependencies)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var feature in dependencies.Keys)
        {
            Visit(feature, dependencies, visited, []);
        }
    }

    private static void Visit(
        string feature,
        Dictionary<string, HashSet<string>> dependencies,
        HashSet<string> visited,
        List<string> path
    )
    {
        if (visited.Contains(feature))
        {
            return;
        }

        Assert.False(
            path.Contains(feature, StringComparer.Ordinal),
            $"Circular feature dependency: {string.Join(" -> ", path.Append(feature))}"
        );
        path.Add(feature);
        foreach (var target in dependencies[feature])
        {
            Visit(target, dependencies, visited, path);
        }

        path.RemoveAt(path.Count - 1);
        visited.Add(feature);
    }

    private static IEnumerable<string> ReferencedFeatures(Type type)
    {
        if (FeatureOf(type) is { } feature)
        {
            yield return feature;
        }

        foreach (var target in type.GetGenericArguments().SelectMany(ReferencedFeatures))
        {
            yield return target;
        }
    }

    private static string? FeatureOf(Type type)
    {
        const string prefix = "FanFan.Api.Features.";
        return type.Namespace is { } ns && ns.StartsWith(prefix, StringComparison.Ordinal)
            ? ns[prefix.Length..].Split('.')[0]
            : null;
    }
}

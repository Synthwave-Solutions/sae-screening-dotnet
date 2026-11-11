using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Sae.Screening.Core;

/// <summary>The team-owned files in /resources: rules, catalogue, prompts. Copied next to the binaries.</summary>
public static class Resources
{
    public static string Root { get; set; } = Path.Combine(AppContext.BaseDirectory, "resources");

    public static string Path_(params string[] parts) => Path.Combine([Root, .. parts]);
    public static string Text(params string[] parts) => File.ReadAllText(Path_(parts));

    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance).IgnoreUnmatchedProperties().Build();

    public static T Yaml<T>(params string[] parts) => Deserializer.Deserialize<T>(Text(parts));
    public static T FromYaml<T>(string yaml) => Deserializer.Deserialize<T>(yaml);

    /// <summary>Fill $name placeholders in a prompt template (same syntax as the Python reference).</summary>
    public static string Fill(string template, IReadOnlyDictionary<string, string> values)
    {
        var s = template;
        foreach (var (k, v) in values.OrderByDescending(kv => kv.Key.Length))
            s = s.Replace("$" + k, v);
        return s;
    }
}

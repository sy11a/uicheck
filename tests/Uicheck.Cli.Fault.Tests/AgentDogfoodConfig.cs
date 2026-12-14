using System.Text.Json;
using System.Text.Json.Serialization;

namespace Uicheck.Cli.Fault.Tests;

// The data of one dogfood: everything the engine (AgentDogfoodEngine) needs to run a headless agent against a guide and
// to judge the outcome. The prompt and the argument lists carry holes {name}: the engine's own ({guide}, {vault}, {work},
// {artifacts}, {record}, {plan}) and the entries of Variables.
internal sealed class AgentDogfoodConfig
{
    private static readonly JsonSerializerOptions _options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    // The environment variable that must be "1" for the dogfood to run.
    public required string GateVariable { get; init; }

    // The guide the agent follows, relative to the repository root.
    public required string Guide { get; init; }

    public required string Prompt { get; init; }

    public required string AllowedTools { get; init; }

    public required decimal MaxBudgetUsd { get; init; }

    public required int LimitMinutes { get; init; }

    // The name prefix of the artifacts directory (in the temp path).
    public required string ArtifactPrefix { get; init; }

    // The directory (below the artifacts) the agent writes its review into.
    public required string VaultDirectory { get; init; }

    public required IReadOnlyDictionary<string, string> Variables { get; init; }

    // The arguments of the tool launcher that stop what the run started.
    public required IReadOnlyList<string> TeardownArgs { get; init; }

    public required DogfoodAnswers Answers { get; init; }

    public required DogfoodReport Report { get; init; }

    public required DogfoodPlan Plan { get; init; }

    public static AgentDogfoodConfig Load(string path)
    {
        return JsonSerializer.Deserialize<AgentDogfoodConfig>(File.ReadAllText(path), _options)
            ?? throw new InvalidDataException("the dogfood config is empty: " + path);
    }
}

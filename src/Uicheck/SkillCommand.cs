using System.CommandLine;
using System.Reflection;
using Uicheck.Core;
using Uicheck.Core.Output;
using Uicheck.Core.Skill;

namespace Uicheck.Cli;

// The skill command: it installs the skill of the tool where an agent finds it
// (decision 0002 B9). The command runs in the client itself: it does not use the host.
internal static class SkillCommand
{
    // The line of an install command line that names no agent.
    internal const string NeedsAgent = "skill install needs --claude or --opencode";

    // The line of an install command line that gives one directory to two agents.
    internal const string DirTakesOneTarget = "--dir takes one target";

    // Adds the skill command and its install command to the root command.
    internal static void Add(RootCommand rootCommand)
    {
        Option<bool> claude = new("--claude")
        {
            Description = "Installs the skill for Claude Code.",
            DefaultValueFactory = _ => false,
        };
        Option<bool> openCode = new("--opencode")
        {
            Description = "Installs the skill for opencode.",
            DefaultValueFactory = _ => false,
        };
        Option<string> directory = new("--dir")
        {
            Description = "Installs the skill to <dir>/uicheck/SKILL.md instead of the home of the agent.",
        };
        Option<bool> force = new("--force")
        {
            Description = "Replaces a file that the tool did not write.",
            DefaultValueFactory = _ => false,
        };

        Command install = new("install") { Description = "Installs the skill of the tool for an agent." };
        install.Add(claude);
        install.Add(openCode);
        install.Add(directory);
        install.Add(force);
        install.Validators.Add(result =>
        {
            bool forClaude = result.GetValue(claude);
            bool forOpenCode = result.GetValue(openCode);
            if (!forClaude && !forOpenCode)
            {
                result.AddError(NeedsAgent);
            }
            else if (forClaude && forOpenCode && result.GetResult(directory) is not null)
            {
                result.AddError(DirTakesOneTarget);
            }
        });
        install.SetAction(result => Run(result, claude, openCode, directory, force));

        Command skill = new("skill") { Description = "The skill of the tool for an agent (decision 0002 B9)." };
        skill.Add(install);
        rootCommand.Add(skill);
    }

    // The version of the tool: the skill ends with it, so that the skill and the tool match.
    internal static string Version()
    {
        return typeof(SkillCommand).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? "0.0.0";
    }

    // The install command: one line per agent, and the worst code of them.
    private static int Run(
        ParseResult result,
        Option<bool> claude,
        Option<bool> openCode,
        Option<string> directory,
        Option<bool> force)
    {
        string version = Version();
        string content = SkillFile.Compose(version, Sections());
        string? dir = result.GetValue(directory);
        bool forced = result.GetValue(force);

        List<SkillAgent> agents = [];
        if (result.GetValue(claude))
        {
            agents.Add(SkillAgent.Claude);
        }

        if (result.GetValue(openCode))
        {
            agents.Add(SkillAgent.OpenCode);
        }

        int code = (int)ExitCode.Ok;
        foreach (SkillAgent agent in agents)
        {
            Answer answer = Install(agent, dir, content, version, forced);
            Console.Out.WriteLine(answer.Line);
            code = Math.Max(code, (int)answer.Code);
        }

        return code;
    }

    // Installs the skill for one agent.
    private static Answer Install(SkillAgent agent, string? dir, string content, string version, bool force)
    {
        // An empty directory would resolve against the current directory, and a control
        // character could forge lines: both are refused, and the value is never echoed.
        if (dir is not null && (string.IsNullOrWhiteSpace(dir) || dir.Any(c => char.IsControl(c))))
        {
            return new Answer(SkillInstall.BadDirectory, ExitCode.Usage);
        }

        string? target;
        try
        {
            target = dir is null ? SkillInstall.TargetPath(
                    agent,
                    name => Environment.GetEnvironmentVariable(name),
                    OperatingSystem.IsWindows()) : SkillInstall.DirectoryTarget(dir);
        }
        catch (Exception exception) when (exception is ArgumentException or PathTooLongException)
        {
            // A directory that is no path: the reason never reaches the console.
            return new Answer(SkillInstall.BadDirectory, ExitCode.Usage);
        }

        return target is null
            ? new Answer(SkillInstall.NoHomeDirectory, ExitCode.Usage)
            : SkillInstall.Write(target, content, version, force);
    }

    // The sections of the compiled layers that have one, in the order of the layers.
    private static IEnumerable<string> Sections()
    {
        foreach (ISiteLayer layer in Program.Layers)
        {
            if (layer is ISkillSection section)
            {
                yield return section.SkillSection;
            }
        }
    }
}

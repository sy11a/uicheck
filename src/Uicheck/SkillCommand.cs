using System.CommandLine;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Uicheck.Core;
using Uicheck.Core.Output;
using Uicheck.Core.Skill;

namespace Uicheck.Cli;

// The skill command: it installs the skill of the tool where an agent finds it.
// The command runs in the client itself: it does not use the host.
internal static class SkillCommand
{
    // The line of an install command line that names no agent.
    internal const string NeedsAgent = "skill install needs --claude or --opencode";

    // The line of an install command line that gives one directory to two agents.
    internal const string DirTakesOneTarget = "--dir takes one target";

    // Adds the skill command and its install command to the root command.
    internal static void Add(RootCommand rootCommand, Option<string> site)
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
        Program.NeedsItsValue(directory, "--dir needs a directory");
        Option<bool> force = new("--force")
        {
            Description = "Replaces a file that the tool did not write.",
            DefaultValueFactory = _ => false,
        };
        Option<string> block = new("--block")
        {
            Description = "Writes the essentials of --site between the uicheck markers of this CLAUDE.md or AGENTS.md.",
        };
        Program.NeedsItsValue(block, "--block needs a path");

        Command install = new("install") { Description = "Installs the skill of the tool for an agent." };
        install.Add(claude);
        install.Add(openCode);
        install.Add(directory);
        install.Add(force);
        install.Add(block);
        install.Validators.Add(result =>
        {
            bool forClaude = result.GetValue(claude);
            bool forOpenCode = result.GetValue(openCode);
            if (!forClaude && !forOpenCode && result.GetResult(block) is null)
            {
                result.AddError(NeedsAgent);
            }
            else if (forClaude && forOpenCode && result.GetResult(directory) is not null)
            {
                result.AddError(DirTakesOneTarget);
            }
        });
        install.SetAction(result => Run(result, new(claude, openCode, directory, force, block, site)));

        Command skill = new("skill") { Description = "The skill of the tool for an agent." };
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

    // The install command: one line per agent, one for the essentials block, and the worst code of them.
    private static int Run(ParseResult result, InstallOptions options)
    {
        string version = Version();
        string content = SkillFile.Compose(version, Sections());
        string? dir = result.GetValue(options.Directory);
        bool forced = result.GetValue(options.Force);

        List<SkillAgent> agents = [];
        if (result.GetValue(options.Claude))
        {
            agents.Add(SkillAgent.Claude);
        }

        if (result.GetValue(options.OpenCode))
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

        if (result.GetResult(options.Block) is not null)
        {
            // The name of the site was checked by the entry point before any command ran.
            string site = result.GetValue(options.Site) ?? Program.DefaultSite;
            Answer answer = SkillBlock.Write(
                result.GetValue(options.Block) ?? string.Empty,
                site,
                OperatingSystem.IsLinux() ? path => OpenRegularFile(path) : path => OpenPlain(path));
            Console.Out.WriteLine(answer.Line);
            code = Math.Max(code, (int)answer.Code);
        }

        return code;
    }

    // Opens a file for reading where no call tells its kind from the handle: the core has checked
    // its attributes (no link, directory, device or reparse point) just before.
    private static SafeFileHandle OpenPlain(string path) =>
        File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);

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

        if (target is null)
        {
            return new Answer(SkillInstall.NoHomeDirectory, ExitCode.Usage);
        }

        // Only Linux has the calls that open an entry without following a link or blocking and
        // tell its kind from the open handle; elsewhere the core looks at what .NET shows.
        return OperatingSystem.IsLinux()
            ? SkillInstall.WriteThroughHandle(target, content, version, force, path => OpenRegularFile(path))
            : SkillInstall.Write(target, content, version, force);
    }

    // Opens the entry once for reading (O_NOFOLLOW: a link is never followed; O_NONBLOCK: a
    // FIFO never blocks the open; O_CLOEXEC), and tells its kind from that descriptor
    // (statx with AT_EMPTY_PATH): the handle of a regular file, an empty one too; null for a
    // link, pipe, socket or device, or when the kind cannot be told. The core then reads the
    // length, the mode and the text from that same descriptor, and disposes the handle.
    private static SafeFileHandle? OpenRegularFile(string path)
    {
        const int ReadOnly = 0;
        const int NonBlocking = 0x800;
        const int CloseOnExec = 0x80000;

        int descriptor;
        try
        {
            descriptor = Program.NativeMethods.Open(path, ReadOnly | NoFollow() | NonBlocking | CloseOnExec);
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            // The C library has no open: the kind cannot be told.
            return null;
        }

        if (descriptor < 0)
        {
            return OpenFailed(Marshal.GetLastPInvokeError());
        }

        // The handle owns the descriptor from here on: it closes it on every path.
        SafeFileHandle handle = new(descriptor, ownsHandle: true);
        if (!IsRegularDescriptor(descriptor))
        {
            handle.Dispose();
            return null;
        }

        return handle;
    }

    // The open that failed: null for a link (O_NOFOLLOW gives ELOOP), a socket (ENXIO) or a
    // device with no driver (ENODEV), all of them no regular file; an exception otherwise.
    private static SafeFileHandle? OpenFailed(int error)
    {
        const int NotPermitted = 1;
        const int NoSuchDeviceOrAddress = 6;
        const int AccessDenied = 13;
        const int NoSuchDevice = 19;
        const int TooManyLinks = 40;

        return error switch
        {
            TooManyLinks or NoSuchDeviceOrAddress or NoSuchDevice => null,
            NotPermitted or AccessDenied => throw new UnauthorizedAccessException(),
            _ => throw new IOException(),
        };
    }

    // Tells whether the open descriptor is a regular file (statx with AT_EMPTY_PATH reads the
    // descriptor itself). A call that fails, or that says nothing of the type, tells no
    // regular file.
    private static bool IsRegularDescriptor(int descriptor)
    {
        const int AtEmptyPath = 0x1000;
        const uint StatxType = 0x00000001;
        const int TypeMask = 0xF000;
        const int Regular = 0x8000;

        try
        {
            StatxBuffer buffer = new();
            int result = Program.NativeMethods.Statx(descriptor, string.Empty, AtEmptyPath, StatxType, ref buffer);
            return result is 0 && (buffer.Mask & StatxType) is not 0 && (buffer.Mode & TypeMask) == Regular;
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            // The C library has no statx: the kind cannot be told.
            return false;
        }
    }

    // O_NOFOLLOW: its value differs between the architectures of Linux.
    private static int NoFollow()
    {
        return RuntimeInformation.ProcessArchitecture is Architecture.Arm or Architecture.Arm64 or Architecture.Ppc64le
            ? 0x8000
            : 0x20000;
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

    // The options of the install command.
    private sealed record InstallOptions(
        Option<bool> Claude,
        Option<bool> OpenCode,
        Option<string> Directory,
        Option<bool> Force,
        Option<string> Block,
        Option<string> Site);
}

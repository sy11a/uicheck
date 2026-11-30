namespace Uicheck.Core.Skill;

/// <summary>
/// The agent a skill is installed for.
/// </summary>
public enum SkillAgent
{
    /// <summary>
    /// Claude Code: <c>~/.claude/skills/uicheck/SKILL.md</c>.
    /// </summary>
    Claude = 0,

    /// <summary>
    /// opencode: <c>~/.config/opencode/skills/uicheck/SKILL.md</c>.
    /// </summary>
    OpenCode = 1,
}

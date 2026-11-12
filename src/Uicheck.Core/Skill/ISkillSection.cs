namespace Uicheck.Core.Skill;

/// <summary>
/// The part of the skill a site layer adds to the skill of the core (decision 0002 B9). A
/// layer that has one implements this interface beside its layer contract.
/// </summary>
public interface ISkillSection
{
    /// <summary>
    /// Gets the section of the layer: markdown that starts with its own heading.
    /// </summary>
    string SkillSection { get; }
}

using Xunit;

namespace Uicheck.Acuui.Tests;

// The actions of a wrapper in the shape of a real Acumatica 2026 R2 screen. The toolbar actions are in
// allActions, the actions outside the screen in actions; act takes the action name, then the display name, then the
// id, and a name matches whole.
public sealed class WrapperActionsTests
{
    // Save & Close comes before Save on purpose: a match by prefix or by "contains" would take it for save.
    private const string RealShape = """
        {
          "containers": [],
          "fields": [],
          "actions": [
            { "id": "screenConfiguration", "actionName": "ActionConfigureScreen", "displayName": "UI Configuration",
              "nonScreenAction": true },
            { "id": "MainToolbarts_Save", "actionName": "Save", "displayName": "Save (outside)" },
            { "id": "selectProject", "actionName": "ActionSelectProject", "displayName": "Select Project...",
              "nonScreenAction": true }
          ],
          "allActions": [
            { "id": "MainToolbarts_SaveCloseToList", "actionName": "SaveCloseToList", "displayName": "Save & Close",
              "visible": true },
            { "id": "MainToolbarts_CopyPaste@SaveTemplate", "actionName": "CopyPaste@SaveTemplate",
              "displayName": "Save as Template...", "parentActionName": "MainToolbarts_CopyPaste" },
            { "id": "MainToolbarts_Save", "actionName": "Save", "displayName": "Save", "visible": true },
            { "id": "MainToolbarts_putOnHold", "actionName": "putOnHold", "displayName": "Hold" },
            { "id": "refreshList", "displayName": "Refresh List" },
            { "id": "a1", "actionName": "Release", "displayName": "Approve" },
            { "id": "a2", "actionName": "Approve", "displayName": "Approve Order" },
            { "id": "archive", "displayName": "Archive Doc" },
            { "id": "MainToolbarts_Arch", "actionName": "ArchiveIt", "displayName": "archive" },
            { "id": "x\" onload=\"", "actionName": "x\"], body", "displayName": "Hostile" },
            { "id": "safeId", "actionName": "a b", "displayName": "Spaced Name" }
          ],
          "toolBar": { "items": [ { "commandName": "Save", "toolTip": "Save (Ctrl+S)" } ] },
          "wrapperType": "screen"
        }
        """;

    private static ScreenWrapper Real() =>
        ScreenWrapper.Parse(RealShape) ?? throw new InvalidOperationException("the real shape must parse");

    [Fact]
    public void Parse_AllActionsThenActions_KeepsTheActionNameOfEach()
    {
        ScreenWrapper wrapper = Real();

        WrapperAction save = Assert.Single(wrapper.Actions, a => a.Id is "MainToolbarts_Save");
        Assert.Equal(new WrapperAction(Id: "MainToolbarts_Save", ActionName: "Save", DisplayName: "Save"), save);
        Assert.Contains(new WrapperAction("screenConfiguration", "ActionConfigureScreen", "UI Configuration"), wrapper.Actions);
        Assert.Contains(new WrapperAction("refreshList", ActionName: null, "Refresh List"), wrapper.Actions);
        Assert.Equal("SaveCloseToList", wrapper.Actions[0].ActionName);
    }

    // The id that is in both lists is kept once, the item of allActions.
    [Fact]
    public void Parse_AnIdInBothLists_IsKeptOnce()
    {
        ScreenWrapper wrapper = Real();

        Assert.Equal(11 + 2, wrapper.Actions.Count);
        _ = Assert.Single(wrapper.Actions, a => a.Id is "MainToolbarts_Save");
        Assert.DoesNotContain(wrapper.Actions, a => a.DisplayName is "Save (outside)");
    }

    // A smaller wrapper without allActions: its actions are read as before, with their action names.
    [Fact]
    public void Parse_OnlyActions_ReadsThem()
    {
        ScreenWrapper wrapper = ScreenWrapper.Parse(
            """{"containers":[],"actions":[{"id":"save","actionName":"Save","displayName":"Save"}]}""")!;

        Assert.Equal([new WrapperAction("save", "Save", "Save")], wrapper.Actions);
    }

    [Theory]
    [InlineData("save", "MainToolbarts_Save")]
    [InlineData("Save", "MainToolbarts_Save")]
    [InlineData("SAVE", "MainToolbarts_Save")]
    [InlineData("SaveCloseToList", "MainToolbarts_SaveCloseToList")]
    [InlineData("savecloseToList", "MainToolbarts_SaveCloseToList")]
    [InlineData("CopyPaste@SaveTemplate", "MainToolbarts_CopyPaste@SaveTemplate")]
    [InlineData("putOnHold", "MainToolbarts_putOnHold")]
    [InlineData("PUTONHOLD", "MainToolbarts_putOnHold")]
    [InlineData("ActionConfigureScreen", "screenConfiguration")]
    public void Action_ByActionName_IgnoringCase(string word, string id)
        => Assert.Equal(id, Real().Action(word)?.Id);

    [Theory]
    [InlineData("hold", "MainToolbarts_putOnHold")]
    [InlineData("Save & Close", "MainToolbarts_SaveCloseToList")]
    [InlineData("save as template...", "MainToolbarts_CopyPaste@SaveTemplate")]
    [InlineData("ui configuration", "screenConfiguration")]
    [InlineData("REFRESH LIST", "refreshList")]
    public void Action_ByDisplayName_IgnoringCase(string word, string id)
        => Assert.Equal(id, Real().Action(word)?.Id);

    [Fact]
    public void Action_ById_WhenNoNameMatches()
        => Assert.Equal("refreshList", Real().Action("refreshList")?.Id);

    // The action name wins over a display name of an action listed before it; the display name over an id.
    [Fact]
    public void Action_TheOrderIsActionNameThenDisplayNameThenId()
    {
        ScreenWrapper wrapper = Real();

        Assert.Equal("a2", wrapper.Action("approve")?.Id);
        Assert.Equal("MainToolbarts_Arch", wrapper.Action("archive")?.Id);
    }

    // save is Save, never Save & Close nor Save as Template...: a name matches whole.
    [Theory]
    [InlineData("Sav")]
    [InlineData("Save &")]
    [InlineData("SaveClose")]
    [InlineData("Template")]
    [InlineData("CopyPaste")]
    [InlineData("nope")]
    [InlineData("")]
    public void Action_APartOfAName_OrAnUnknownWord_IsNull(string word)
        => Assert.Null(Real().Action(word));

    [Fact]
    public void Action_Save_IsNeverSaveAndClose()
    {
        WrapperAction? save = Real().Action("save");

        Assert.NotNull(save);
        Assert.Equal("Save", save.ActionName);
        Assert.Equal("MainToolbarts_Save", save.Id);
    }

    // An action whose action name and id are both unsafe is never addressed; a safe id keeps an unsafe name usable.
    [Fact]
    public void Action_UnsafeNameAndId_IsNull_ASafeIdIsEnough()
    {
        ScreenWrapper wrapper = Real();

        Assert.Null(wrapper.Action("Hostile"));
        Assert.Null(wrapper.Action("x\"], body"));
        Assert.Equal("safeId", wrapper.Action("Spaced Name")?.Id);
        Assert.False(ScreenWrapper.IsAddressable(new WrapperAction("x\" onload=\"", "x\"], body", "Hostile")));
        Assert.True(ScreenWrapper.IsAddressable(new WrapperAction("x y", "Save", "Save")));
        Assert.True(ScreenWrapper.IsAddressable(new WrapperAction("safeId", "a b", DisplayName: null)));
        Assert.False(ScreenWrapper.IsAddressable(new WrapperAction(Id: null, ActionName: null, "Only a label")));
    }

    [Theory]
    [InlineData("Save", true)]
    [InlineData("CopyPaste@SaveTemplate", true)]
    [InlineData("Ns.Action-1_x", true)]
    [InlineData("x\"], body", false)]
    [InlineData("a b", false)]
    [InlineData("a\\b", false)]
    [InlineData("a'b", false)]
    [InlineData("a\nb", false)]
    [InlineData("@Save", false)]
    [InlineData("1Save", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSafeActionName_TellsTheRule(string? text, bool expected)
        => Assert.Equal(expected, ScreenAddress.IsSafeActionName(text));

    [Theory]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public void IsSafeActionName_IsBoundedTo128Characters(int length, bool expected)
        => Assert.Equal(expected, ScreenAddress.IsSafeActionName(new string('a', length)));

    [Theory]
    [InlineData("Save", "[data-cmd=\"Save\"]:visible")]
    [InlineData("CopyPaste@SaveTemplate", "[data-cmd=\"CopyPaste@SaveTemplate\"]:visible")]
    public void CommandSelector_IsTheVisibleButtonOfTheActionName(string name, string selector)
        => Assert.Equal(selector, ScreenAddress.CommandSelector(name));

    [Theory]
    [InlineData("x\"], body")]
    [InlineData("a b")]
    [InlineData("")]
    public void CommandSelector_AnUnsafeName_Throws(string name)
        => Assert.Throws<ArgumentException>(() => ScreenAddress.CommandSelector(name));

    // The element selector takes the hidden item of a closed menu as well: no :visible.
    [Theory]
    [InlineData("Save", "[data-cmd=\"Save\"]")]
    [InlineData("CopyPaste@SaveTemplate", "[data-cmd=\"CopyPaste@SaveTemplate\"]")]
    public void CommandElementSelector_IsEveryElementOfTheActionName_ShownOrHidden(string name, string selector)
        => Assert.Equal(selector, ScreenAddress.CommandElementSelector(name));

    [Fact]
    public void CommandSelector_IsTheElementSelectorLimitedToTheVisibleOnes()
        => Assert.Equal(ScreenAddress.CommandElementSelector("putOnHold") + ":visible", ScreenAddress.CommandSelector("putOnHold"));

    [Theory]
    [InlineData("x\"], body")]
    [InlineData("a b")]
    [InlineData("")]
    public void CommandElementSelector_AnUnsafeName_Throws(string name)
        => Assert.Throws<ArgumentException>(() => ScreenAddress.CommandElementSelector(name));

    [Fact]
    public void CommandElementSelector_Null_Throws()
        => Assert.Throws<ArgumentNullException>(() => ScreenAddress.CommandElementSelector(null!));

    // An item of the menu of another action keeps the id of that action; an action of its own has none.
    [Fact]
    public void Parse_AMenuItem_KeepsItsParentActionName_AnActionOfItsOwnHasNone()
    {
        ScreenWrapper wrapper = Real();

        Assert.Equal(
            new WrapperAction("MainToolbarts_CopyPaste@SaveTemplate", "CopyPaste@SaveTemplate", "Save as Template...", "MainToolbarts_CopyPaste"),
            Assert.Single(wrapper.Actions, a => a.Id is "MainToolbarts_CopyPaste@SaveTemplate"));
        Assert.Null(Assert.Single(wrapper.Actions, a => a.Id is "MainToolbarts_Save").ParentActionName);
        Assert.Null(Assert.Single(wrapper.Actions, a => a.Id is "screenConfiguration").ParentActionName);
    }

    // The spill lists the action names act takes (the id of an action without a safe one), each name once, in the
    // order of the wrapper; an action with neither is left out.
    [Fact]
    public void MapLines_ListTheActionNames_ThenTheIdOfAnActionWithoutOne()
    {
        IReadOnlyList<string> lines = MapFormat.Lines(Real());

        Assert.Equal(
            "actions: SaveCloseToList CopyPaste@SaveTemplate (menu) Save putOnHold refreshList Release Approve archive ArchiveIt"
            + " safeId ActionConfigureScreen ActionSelectProject",
            Assert.Single(lines));
    }

    // Two actions with the same action name (ids differ): the name is listed once.
    [Fact]
    public void MapLines_AnActionNameTwice_IsListedOnce()
    {
        ScreenWrapper wrapper = ScreenWrapper.Parse(
            """{"containers":[],"allActions":[{"id":"t1","actionName":"Save"},{"id":"t2","actionName":"save"}],"actions":[{"id":"go"}]}""")!;

        Assert.Equal(["actions: Save go"], MapFormat.Lines(wrapper));
    }

    // An action in the menu of another one is marked (menu), whether it is named by its action name or by its id;
    // an empty parentActionName is no menu.
    [Fact]
    public void MapLines_AnActionInAMenu_IsMarkedMenu_TheOthersAreNot()
    {
        ScreenWrapper wrapper = ScreenWrapper.Parse(
            """
            {"containers":[],"allActions":[
              {"id":"MainToolbarts_Schedule","actionName":"Schedule","displayName":"Schedule"},
              {"id":"MainToolbarts_ScheduleAdd","actionName":"ScheduleAdd","displayName":"Add","parentActionName":"MainToolbarts_Schedule"},
              {"id":"ScheduleView","displayName":"View","parentActionName":"MainToolbarts_Schedule"},
              {"id":"MainToolbarts_Save","actionName":"Save","displayName":"Save","parentActionName":""}
            ]}
            """)!;

        Assert.Equal(["actions: Schedule ScheduleAdd (menu) ScheduleView (menu) Save"], MapFormat.Lines(wrapper));
    }
}

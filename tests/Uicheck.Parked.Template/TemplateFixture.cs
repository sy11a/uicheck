using NUnit.Framework;
using Uicheck.Testing;

namespace Parked;

// The empty fixture of the template: it proves that a parked test compiles in this project
// (the namespace, the usings and the base that uicheck park writes). It sits at the root of the
// project, compiled by the in-repo Compile item of Uicheck.Parked.Template.csproj, outside the
// shipped parked/*.cs, and is never shipped.
[TestFixture]
public sealed class TemplateFixture : ParkedTest
{
    protected override string Site => "template";
}

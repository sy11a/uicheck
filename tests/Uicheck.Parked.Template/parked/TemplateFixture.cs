#pragma warning disable IDE0130 // uicheck park writes every test in the namespace Parked, whatever the folder.
using NUnit.Framework;
using Uicheck.Testing;

namespace Parked;

// The empty fixture of the template: it proves that a parked test compiles in this project
// (the namespace, the usings and the base that uicheck park writes). It is never shipped.
[TestFixture]
public sealed class TemplateFixture : ParkedTest
{
    protected override string Site => "template";
}

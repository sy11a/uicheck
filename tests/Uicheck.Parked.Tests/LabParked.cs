using Uicheck.Testing;

namespace Uicheck.Parked.Tests;

// The parked test the tests drive: a ParkedTest whose step helpers (protected internal) the lab tests call
// directly. Its name is the name of the type of a parked test: ASCII capital, letters and digits.
internal sealed class LabParked(string site) : ParkedTest
{
    protected override string Site => site;
}

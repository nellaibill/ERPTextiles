using TextileErp.Application.Masters;

namespace TextileErp.Tests.Integration;

[Collection("api")]
public class MasterTests(ApiFixture api)
{
    private PartyDto Party(string? gstin, string? state) =>
        new(0, null, api.Unique("Party "), PartyType.Customer, gstin, null, state, null, null, null, null, null, null, 0, 0, null, null, null, 0, true, 0);

    private static string Gstin(string first14) => first14 + Gst.GstinCheckChar(first14 + "0");

    [DbFact]
    public async Task Party_state_may_be_left_blank_and_is_taken_from_the_gstin()
    {
        // The form says the state is taken from the GSTIN when left blank: the API must not refuse a blank state first.
        var karnataka = Gstin("29ABCDE1234F1Z");
        var withGstin = await api.PostAsync<PartyDto>("masters/parties", Party(karnataka, null));
        Assert.Equal("29", withGstin.StateCode);
        Assert.Equal("ABCDE1234F", withGstin.Pan);

        // A walk-in style customer with neither: accepted, and billed as within the shop's own state.
        var plain = await api.PostAsync<PartyDto>("masters/parties", Party(null, null));
        Assert.Equal("", plain.StateCode);
    }

    [DbFact]
    public async Task A_mistyped_gstin_is_reported_against_the_gstin_field()
    {
        // The screens place each message under the field named by its key, so the key must match the form field.
        var problem = await api.PostRefusedAsync("masters/parties", Party("33ABCDE1234F1Z5", null));
        Assert.Contains("\"gstin\"", problem);
        Assert.Contains("check digit", problem);
    }

    [DbFact]
    public async Task Branch_state_may_be_left_blank()
    {
        var code = api.Unique("B")[..8];
        var branch = await api.PostAsync<BranchDto>("masters/branches", new BranchDto(0, code, api.Unique("Branch "), null, null, null, null, null, false, 0));
        Assert.Equal("", branch.StateCode);
    }
}

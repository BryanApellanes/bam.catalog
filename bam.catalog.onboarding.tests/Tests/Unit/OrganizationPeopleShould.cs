using Bam.Data.Objects;
using Bam.Protocol.Claims;
using Bam.Test;

namespace Bam.Catalog.Onboarding.Tests.Unit;

/// <summary>
/// Undoing an organization that holds people changes nothing (bamtk#518): the organization step reads the tenant's
/// occupancy before any step is undone, and an answer it can't read counts as holding people.
/// </summary>
[UnitTestMenu("Organization people Should", Selector = "orgpeople")]
public class OrganizationPeopleShould : UnitTestMenuContainer
{
    private static readonly OnboardingOrder ContosoWithBrand = OnboardingStores.Contoso with { Brands = new[] { new OnboardingBrand { Handle = "fourthcoffee", Name = "Fourth Coffee", Applications = new[] { "identity" } } } };

    [UnitTest]
    public void UndoAnOrganizationThatHoldsNobody()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(UndoAnOrganizationThatHoldsNobody));

        When.A<OrganizationPeopleShould>("undoes contoso while its occupancy reads empty", () => this, _ =>
        {
            MemoryOrganizations profiles = new MemoryOrganizations();
            MemoryTenantOccupancy occupancy = new MemoryTenantOccupancy();
            OnboardingRun run = OnboardingStores.Run(profiles, store, new MemoryNameClaims(), occupancy);
            run.Apply(ContosoWithBrand, "owner");
            OnboardingResult undone = run.Undo(ContosoWithBrand.Key, "owner");
            return new EmptyOutcome(undone, occupancy.Reads, Rows(store), profiles.FindOrganizationByHandle("contoso") is null);
        })
        .TheTest
        .ShouldPass<EmptyOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the undo goes ahead ({outcome.Undone.Failure ?? "finished"})", outcome.Undone.Finished);
            because.ItsTrue($"having read the occupancy before and after the holds ({outcome.Reads})", outcome.Reads == 2);
            because.ItsTrue("and nothing is left", outcome.Rows == 0 && outcome.OrganizationGone);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseAnOrganizationThatHoldsPeopleUntilTheyLeave()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(RefuseAnOrganizationThatHoldsPeopleUntilTheyLeave));

        When.A<OrganizationPeopleShould>("undoes contoso while it holds two members, an admin and a pending acceptance, applies again, then undoes after they leave", () => this, _ =>
        {
            MemoryOrganizations profiles = new MemoryOrganizations();
            MemoryNameClaims claims = new MemoryNameClaims();
            MemoryTenantOccupancy occupancy = new MemoryTenantOccupancy();
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims, occupancy);
            run.Apply(ContosoWithBrand, "owner");
            string tenant = claims.Peek("contoso")!.TenantId;
            int rows = Rows(store);
            occupancy.Set(tenant, new TenantOccupancyResult.HoldsPeople(2, 1, 0, 1));
            claims.Calls.Clear();
            string refused = OnboardingStores.Catch(() => run.Undo(ContosoWithBrand.Key, "owner"));
            Untouched untouched = new Untouched(Rows(store) == rows, profiles.FindOrganizationByHandle("contoso") is not null, claims.Peek("contoso")!.State == NameClaimState.Claimed && claims.Peek("fourthcoffee")!.State == NameClaimState.Claimed, claims.Calls.All(call => call.StartsWith("Owner", StringComparison.Ordinal)), new RepositoryOnboardingLedger(store).FindOrder(ContosoWithBrand.Key)!.UndoState);
            OnboardingResult applied = run.Apply(ContosoWithBrand, "owner");
            occupancy.Set(tenant, new TenantOccupancyResult.Empty());
            OnboardingResult undone = run.Undo(ContosoWithBrand.Key, "owner");
            return new PeopleOutcome(refused, untouched, applied, undone, Rows(store));
        })
        .TheTest
        .ShouldPass<PeopleOutcome>((because, outcome) =>
        {
            because.ItsTrue($"undo is refused, naming the counts ({outcome.Refused})", outcome.Refused == "OnboardingRefusedException: Nothing was undone. organization: the organization holds people (2 members, 1 admins, 0 operators, 1 pending acceptances)");
            because.ItsTrue("nothing was removed: hosts, brands, the answer and the organization are there", outcome.Untouched.RowsKept && outcome.Untouched.OrganizationKept);
            because.ItsTrue("no name was held", outcome.Untouched.NamesClaimed && outcome.Untouched.OnlyReads);
            because.ItsTrue($"the order isn't left mid-undo ({outcome.Untouched.State})", outcome.Untouched.State == OnboardingUndoState.None);
            because.ItsTrue($"so apply still works ({outcome.Applied.Failure ?? "finished"})", outcome.Applied.Finished);
            because.ItsTrue($"and once they leave, undo works ({outcome.Undone.Failure ?? "finished"}, {outcome.RowsLeft} rows left)", outcome.Undone.Finished && outcome.RowsLeft == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseWhenThePeopleCantBeRead()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(RefuseWhenThePeopleCantBeRead));

        When.A<OrganizationPeopleShould>("undoes contoso while its occupancy is unreadable, then while reading it throws", () => this, _ =>
        {
            MemoryOrganizations profiles = new MemoryOrganizations();
            MemoryNameClaims claims = new MemoryNameClaims();
            MemoryTenantOccupancy occupancy = new MemoryTenantOccupancy();
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims, occupancy);
            run.Apply(ContosoWithBrand, "owner");
            int rows = Rows(store);
            occupancy.Default = new TenantOccupancyResult.Unreadable();
            string unreadable = OnboardingStores.Catch(() => run.Undo(ContosoWithBrand.Key, "owner"));
            OnboardingRun throwing = OnboardingStores.Run(profiles, store, claims, new ThrowingOccupancy());
            string threw = OnboardingStores.Catch(() => throwing.Undo(ContosoWithBrand.Key, "owner"));
            return new UnreadableOutcome(unreadable, threw, Rows(store) == rows && profiles.FindOrganizationByHandle("contoso") is not null && claims.Peek("contoso")!.State == NameClaimState.Claimed);
        })
        .TheTest
        .ShouldPass<UnreadableOutcome>((because, outcome) =>
        {
            const string Refusal = "OnboardingRefusedException: Nothing was undone. organization: the organization's people couldn't be read, so it may hold people";
            because.ItsTrue($"an unreadable answer refuses, as holding people would ({outcome.Unreadable})", outcome.Unreadable == Refusal);
            because.ItsTrue($"and so does a read that throws ({outcome.Threw})", outcome.Threw == Refusal);
            because.ItsTrue("nothing was removed or held", outcome.Untouched);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static int Rows(ObjectDataRepository store) =>
        store.RetrieveAll<HostData>().Count() + store.RetrieveAll<BrandData>().Count() + store.RetrieveAll<ListingAnswerData>().Count();

    private sealed class ThrowingOccupancy : ITenantOccupancy
    {
        public Task<TenantOccupancyResult> ReadAsync(string tenantId, CancellationToken cancellationToken = default) => throw new TimeoutException("the profile store didn't answer");
    }

    private sealed record Untouched(bool RowsKept, bool OrganizationKept, bool NamesClaimed, bool OnlyReads, OnboardingUndoState State);

    private sealed record EmptyOutcome(OnboardingResult Undone, int Reads, int Rows, bool OrganizationGone);

    private sealed record PeopleOutcome(string Refused, Untouched Untouched, OnboardingResult Applied, OnboardingResult Undone, int RowsLeft);

    private sealed record UnreadableOutcome(string Unreadable, string Threw, bool Untouched);
}

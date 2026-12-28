using FluentAssertions;
using ManyHands.Core;
using ManyHands.Data;

namespace ManyHands.Tests;

/// <summary>
/// The CRM: organizations, their people and tasks, and the timeline that
/// gathers everything said to them.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class CrmTests(DatabaseFixture db)
{
    private CrmRepository Crm => new(db.DataSource);

    private Task<Guid> OrganizationAsync(string? externalRef = null) =>
        Crm.CreateOrganizationAsync(
            new OrganizationFields(OrganizationKind.CongressionalOffice, $"Office {Guid.NewGuid():N}", null, null, null, "PA", "03"),
            externalRef, createdBy: null);

    [Fact]
    public async Task Importing_the_same_office_twice_finds_the_same_organization()
    {
        var bioguide = $"T{Guid.NewGuid():N}"[..8];

        var first = await OrganizationAsync(bioguide);
        var second = await OrganizationAsync(bioguide);

        second.Should().Be(first);
    }

    [Fact]
    public async Task A_removed_organization_is_hidden_and_its_history_kept()
    {
        var org = await OrganizationAsync();
        await Crm.LogInteractionAsync(org, null, null, InteractionKind.Call, DateTimeOffset.UtcNow, "Called.", null);

        (await Crm.DeleteOrganizationAsync(org)).Should().BeTrue();

        (await Crm.GetOrganizationAsync(org)).Should().BeNull();
        (await Crm.GetOrganizationsAsync()).Should().NotContain(o => o.Id == org);
        (await Crm.GetTimelineAsync(organizationId: org)).Should().ContainSingle();
    }

    [Fact]
    public async Task What_was_said_to_a_contact_shows_on_their_organization()
    {
        var org = await OrganizationAsync();
        var contact = await Crm.SaveContactAsync(null, org, "Jamie Staffer", "Scheduler", null, null, null);

        await Crm.LogInteractionAsync(null, contact, null, InteractionKind.Meeting, DateTimeOffset.UtcNow, "Met in the district office.", null);

        var entry = (await Crm.GetTimelineAsync(organizationId: org)).Should().ContainSingle().Subject;
        entry.ContactName.Should().Be("Jamie Staffer");
        entry.Kind.Should().Be(InteractionKind.Meeting);
    }

    [Fact]
    public async Task A_task_is_done_once_and_late_only_while_open()
    {
        var org = await OrganizationAsync();
        var id = await Crm.AddTaskAsync("Send the letter", null, org, new DateOnly(2026, 1, 1), null);
        var today = new DateOnly(2026, 2, 1);

        var open = (await Crm.GetTasksAsync(CrmTaskStatus.Open, organizationId: org)).Should().ContainSingle().Subject;
        open.IsOverdueOn(today).Should().BeTrue();

        await Crm.SetTaskStatusAsync(id, CrmTaskStatus.Done);

        (await Crm.GetTasksAsync(CrmTaskStatus.Open, organizationId: org)).Should().BeEmpty();
        (await Crm.GetTasksAsync(organizationId: org)).Single().IsOverdueOn(today).Should().BeFalse();
    }

    [Fact]
    public async Task Importing_an_official_from_the_directory_makes_an_organization_once()
    {
        var bioguide = $"Z{Guid.NewGuid():N}"[..7];
        await new FederalOfficialsRepository(db.DataSource).UpsertAsync(new FederalOfficial(
            bioguide, "Robin Rivera", "house", "PA", "03", "Democrat", null, "https://rivera.house.gov", null, null));

        await using var portal = new PortalFactory(db.ConnectionString);
        var organizer = portal.Browser();
        await Forms.SignInAsync(organizer, db.DataSource,
            (await TestData.VolunteerAsync(db.DataSource, role: VolunteerRole.Organizer)).Id);

        var first = await Forms.SubmitAsync(organizer, $"{ManyHandsPaths.CrmOfficials}?state=PA", "import", ("Import.BioguideId", bioguide));
        var second = await Forms.SubmitAsync(organizer, $"{ManyHandsPaths.CrmOfficials}?state=PA", "import", ("Import.BioguideId", bioguide));

        first.Headers.Location!.PathAndQuery.Should().Be(second.Headers.Location!.PathAndQuery);
        var org = await Crm.GetOrganizationAsync(Guid.Parse(first.Headers.Location.PathAndQuery.Split('/').Last()));
        org!.Name.Should().Be("Office of Robin Rivera");
        org.ExternalRef.Should().Be(bioguide);
    }
}

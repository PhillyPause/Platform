using ManyHands.Core;

namespace ManyHands.Tests;

/// <summary>The Outreach Kit's rules: how an ask moves, what comes next, and when to stop.</summary>
public sealed class PartnerAsksTests
{
    private static readonly DateOnly Today = new(2027, 1, 8);

    private static PartnerAsk Ask(
        EngagementStatus status, AskRung rung = AskRung.Share, DateOnly? eventOn = null,
        DateOnly? asked = null, DateOnly? followedUp = null, DateOnly? replied = null, bool theirTurn = false) =>
        new(Guid.NewGuid(), Guid.NewGuid(), rung, status, null, null, eventOn, asked, followedUp, replied, theirTurn);

    [Theory]
    [InlineData(EngagementStatus.Draft, PartnerStep.Wrote, EngagementStatus.Outreach)]
    [InlineData(EngagementStatus.Draft, PartnerStep.Replied, EngagementStatus.Scheduling)]
    [InlineData(EngagementStatus.Outreach, PartnerStep.FollowedUp, EngagementStatus.Outreach)]
    [InlineData(EngagementStatus.Outreach, PartnerStep.Replied, EngagementStatus.Scheduling)]
    [InlineData(EngagementStatus.Outreach, PartnerStep.SaidYes, EngagementStatus.Confirmed)]
    [InlineData(EngagementStatus.Outreach, PartnerStep.SaidNo, EngagementStatus.Declined)]
    [InlineData(EngagementStatus.Outreach, PartnerStep.NoReply, EngagementStatus.NoReply)]
    [InlineData(EngagementStatus.Scheduling, PartnerStep.Wrote, EngagementStatus.Scheduling)]
    [InlineData(EngagementStatus.Scheduling, PartnerStep.SaidYes, EngagementStatus.Confirmed)]
    [InlineData(EngagementStatus.Confirmed, PartnerStep.Happened, EngagementStatus.Completed)]
    [InlineData(EngagementStatus.NoReply, PartnerStep.Replied, EngagementStatus.Scheduling)]
    [InlineData(EngagementStatus.Declined, PartnerStep.Note, EngagementStatus.Declined)]
    public void A_step_moves_an_ask(EngagementStatus from, PartnerStep step, EngagementStatus to) =>
        Assert.Equal(to, Assert.IsType<AskMove.To>(PartnerRules.Apply(from, followedUp: false, step)).Status);

    [Fact]
    public void Nobody_is_followed_up_twice()
    {
        Assert.IsType<AskMove.To>(PartnerRules.Apply(EngagementStatus.Outreach, followedUp: false, PartnerStep.FollowedUp));
        Assert.IsType<AskMove.Refused>(PartnerRules.Apply(EngagementStatus.Outreach, followedUp: true, PartnerStep.FollowedUp));
    }

    [Theory]
    [InlineData(EngagementStatus.Outreach, PartnerStep.Wrote)]
    [InlineData(EngagementStatus.Draft, PartnerStep.FollowedUp)]
    [InlineData(EngagementStatus.Draft, PartnerStep.NoReply)]
    [InlineData(EngagementStatus.Scheduling, PartnerStep.NoReply)]
    [InlineData(EngagementStatus.Declined, PartnerStep.Wrote)]
    [InlineData(EngagementStatus.NoReply, PartnerStep.FollowedUp)]
    [InlineData(EngagementStatus.Completed, PartnerStep.SaidNo)]
    public void A_step_that_makes_no_sense_is_refused(EngagementStatus from, PartnerStep step) =>
        Assert.NotEmpty(Assert.IsType<AskMove.Refused>(PartnerRules.Apply(from, followedUp: false, step)).Why);

    [Theory]
    [InlineData(PartnerStage.New, PartnerStep.Wrote, PartnerStage.InTouch)]
    [InlineData(PartnerStage.InTouch, PartnerStep.SaidYes, PartnerStage.Helping)]
    [InlineData(PartnerStage.Helping, PartnerStep.Wrote, PartnerStage.Helping)]
    [InlineData(PartnerStage.Helping, PartnerStep.SaidNo, PartnerStage.Helping)]
    [InlineData(PartnerStage.Partner, PartnerStep.SaidYes, PartnerStage.Partner)]
    [InlineData(PartnerStage.NotNow, PartnerStep.Replied, PartnerStage.InTouch)]
    [InlineData(PartnerStage.NotNow, PartnerStep.Note, PartnerStage.NotNow)]
    public void The_stage_moves_forward_by_itself_and_never_back(PartnerStage from, PartnerStep step, PartnerStage to) =>
        Assert.Equal(to, PartnerRules.StageAfter(from, step));

    [Theory]
    [InlineData(EngagementStatus.Draft, PartnerStep.Wrote)]
    [InlineData(EngagementStatus.Outreach, PartnerStep.FollowedUp)]
    [InlineData(EngagementStatus.Scheduling, PartnerStep.Wrote)]
    [InlineData(EngagementStatus.Confirmed, PartnerStep.Wrote)]
    [InlineData(EngagementStatus.Completed, PartnerStep.Note)]
    [InlineData(EngagementStatus.Declined, PartnerStep.Note)]
    [InlineData(EngagementStatus.NoReply, PartnerStep.FollowedUp)]
    public void What_writing_amounts_to_depends_on_where_the_ask_stands(EngagementStatus status, PartnerStep step) =>
        Assert.Equal(step, PartnerRules.StepForWriting(status));

    [Fact]
    public void The_follow_up_falls_due_a_week_after_asking()
    {
        var waiting = PartnerRules.Next(Ask(EngagementStatus.Outreach, asked: Today.AddDays(-6)), true, Today);
        var due = PartnerRules.Next(Ask(EngagementStatus.Outreach, asked: Today.AddDays(-7)), true, Today);

        Assert.Equal(new NextStep(NextKind.FollowUp, Today.AddDays(1), IsDue: false), waiting);
        Assert.Equal(new NextStep(NextKind.FollowUp, Today, IsDue: true), due);
    }

    [Fact]
    public void A_week_after_the_follow_up_it_is_time_to_stop()
    {
        var waiting = PartnerRules.Next(Ask(EngagementStatus.Outreach, asked: Today.AddDays(-13), followedUp: Today.AddDays(-6)), true, Today);
        var due = PartnerRules.Next(Ask(EngagementStatus.Outreach, asked: Today.AddDays(-14), followedUp: Today.AddDays(-7)), true, Today);

        Assert.Equal((NextKind.Close, false), (waiting.Kind, waiting.IsDue));
        Assert.Equal((NextKind.Close, true), (due.Kind, due.IsDue));
    }

    [Fact]
    public void Someone_who_answered_is_waiting_on_us_until_we_write_back()
    {
        var ours = PartnerRules.Next(Ask(EngagementStatus.Scheduling, replied: Today), true, Today);
        var theirs = PartnerRules.Next(
            Ask(EngagementStatus.Scheduling, followedUp: Today, replied: Today.AddDays(-1), theirTurn: true), true, Today);

        Assert.Equal((NextKind.Answer, true), (ours.Kind, ours.IsDue));
        Assert.Equal((NextKind.FollowUp, false), (theirs.Kind, theirs.IsDue));
    }

    [Fact]
    public void A_yes_is_to_be_thanked_once_the_event_is_over()
    {
        var ahead = PartnerRules.Next(Ask(EngagementStatus.Confirmed, eventOn: Today), true, Today);
        var over = PartnerRules.Next(Ask(EngagementStatus.Confirmed, eventOn: Today.AddDays(-1)), true, Today);

        Assert.Equal(NextKind.MakeItHappen, ahead.Kind);
        Assert.Equal((NextKind.MarkDone, true), (over.Kind, over.IsDue));
    }

    [Fact]
    public void With_nobody_to_write_to_the_first_step_is_to_find_someone()
    {
        Assert.False(PartnerRules.KnowWhereToWrite(0, "Website"));
        Assert.False(PartnerRules.KnowWhereToWrite(0, null));
        Assert.True(PartnerRules.KnowWhereToWrite(0, "Meetup group; organizer DM"));
        Assert.True(PartnerRules.KnowWhereToWrite(1, "Website"));

        Assert.Equal(NextKind.FindSomeone, PartnerRules.Next(PartnerStage.New, [], false, Today).Kind);
        Assert.Equal(new NextStep(NextKind.Ask, Rung: AskRung.Share), PartnerRules.Next(PartnerStage.New, [], true, Today));
    }

    [Fact]
    public void What_is_due_comes_before_what_is_only_open()
    {
        var next = PartnerRules.Next(PartnerStage.InTouch,
            [Ask(EngagementStatus.Outreach, asked: Today), Ask(EngagementStatus.Scheduling, replied: Today)], true, Today);

        Assert.Equal(NextKind.Answer, next.Kind);
    }

    [Fact]
    public void One_ask_done_earns_the_next_rung_and_the_top_has_none()
    {
        var after = PartnerRules.Next(PartnerStage.Helping, [Ask(EngagementStatus.Completed)], true, Today);

        Assert.Equal((NextKind.AskForMore, AskRung.Table), (after.Kind, after.Rung));
        Assert.Null(PartnerRules.NextRung([Ask(EngagementStatus.Completed, AskRung.SharedAction)]));
        Assert.Equal(AskRung.Share, PartnerRules.NextRung([Ask(EngagementStatus.Declined, AskRung.CoHost)]));
    }

    [Fact]
    public void Nobody_who_said_no_or_is_being_left_be_has_a_next_step()
    {
        Assert.Equal(NextStep.None, PartnerRules.Next(PartnerStage.InTouch, [Ask(EngagementStatus.Declined)], true, Today));
        Assert.Equal(NextStep.None, PartnerRules.Next(PartnerStage.InTouch, [Ask(EngagementStatus.NoReply)], true, Today));
        Assert.Equal(NextStep.None, PartnerRules.Next(PartnerStage.NotNow, [], true, Today));
    }

    [Theory]
    [InlineData(NextKind.FollowUp, true, "Follow up now")]
    [InlineData(NextKind.FollowUp, false, "Follow up 1/8")]
    [InlineData(NextKind.Close, false, "Wait until 1/8, then stop")]
    [InlineData(NextKind.Nothing, false, "")]
    public void The_next_step_reads_in_a_few_words(NextKind kind, bool due, string words) =>
        Assert.Equal(words, PartnerText.Next(new NextStep(kind, Today, due), d => $"{d.Month}/{d.Day}"));

    [Theory]
    [InlineData(1, "Website", InteractionKind.Email)]
    [InlineData(0, "hello@example.test", InteractionKind.Email)]
    [InlineData(0, "Contact form on website", InteractionKind.WebForm)]
    [InlineData(0, "Meetup organizer DM", InteractionKind.Message)]
    public void The_likely_channel_is_guessed_from_how_to_reach_them(int withEmail, string channel, InteractionKind expected) =>
        Assert.Equal(expected, PartnerRules.LikelyChannel(withEmail, channel));
}

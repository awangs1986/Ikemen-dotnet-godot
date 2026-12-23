using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;

internal sealed partial class LocalVersusFlow
{
    internal sealed record CampaignSelection(TeamMode Format, IReadOnlyList<Pick> Members,
        TeamMode OpponentFormat, int OpponentSize, ScreenpackStagePortrait? Stage, ScreenpackStageSelection StageMenu);

    private sealed class CooperativeTeam(TeamMode mode, Side[] members, bool queued)
    {
        public TeamMode Mode { get; } = mode;
        public Side[] Members { get; } = members;
        public Side? NextMember => Members.FirstOrDefault(member => member.Picked is null);
        public int PortraitController { get; set; } = (queued ? members[0] : members[^1]).CooperativeController;
    }

    private readonly HashSet<int>[] cooperativeReservations = [new(), new()];
    private readonly CooperativeTeam?[] cooperativeTeams = new CooperativeTeam?[2];
    private readonly Action<CampaignSelection>? launchCampaign;
    private readonly (TeamMode Mode, int Size)? previousCooperativeTeam;
    private bool IsOnlineCooperative => mode is Mode.NetplayTeamCoop or Mode.NetplaySurvivalCoop;
    private bool IsCooperativeCampaign => IsOnlineCooperative || mode is Mode.TeamCoop or Mode.SurvivalCoop;
    private bool IsVersusCoop => mode == Mode.VersusCoop;
    private bool IsCooperative => IsCooperativeCampaign || IsVersusCoop;

    private void BeginCooperativeRoster(int index, TeamMode format, int size)
    {
        // Each player owns one member. The placement in the lineup is independent of who confirmed first.
        var members = new Side[size];
        var side = sides[index];
        members[0] = side;
        var remembered = index == 0 ? previous?.FirstTeam : previous?.SecondTeam;
        for (int member = 1; member < members.Length; member++)
        {
            int controller = IsVersusCoop ? side.Number + member * 2 : member + 1;
            members[member] = new(this, side.Number, remembered?.SelectionOrder.ElementAtOrDefault(member)?.Cell,
                controller, cooperativeReservations[index]);
        }
        var team = new CooperativeTeam(format, members, queued: roster.Layout.CooperativeQueue || IsCooperativeCampaign);
        cooperativeTeams[index] = team;
        page = Page.Characters;
        foreach (var member in members)
        {
            member.SetPortraitTeamSize(members.Length);
            member.SetVisible(CooperativeTurn(member));
        }
        UpdateCooperativePortraits(team);
    }

    private bool CooperativeTurn(Side member) => member.Picked is null &&
        (!roster.Layout.CooperativeQueue || cooperativeTeams[member.Number - 1]?.NextMember == member);

    private bool HandleCooperativeRosterInput(int index, InputEvent input)
    {
        var team = cooperativeTeams[index]!;
        if (IsVersusCoop && !team.Members.Any(member => member.InPalette) &&
            team.Members.Any(member => devices.MatchesPress(member.CooperativeController, input, selectCancel)))
        {
            Cancel();
            return true;
        }
        foreach (var member in team.Members)
        {
            if (!CooperativeTurn(member)) continue;
            if (IsCooperativeCampaign && !member.InPalette && devices.MatchesPress(member.CooperativeController, input, selectCancel))
            {
                Cancel();
                return true;
            }
            member.HandlePress(input);
        }
        return false;
    }

    private void AdvanceRecordedCampaignTeam(TwoPlayerInputFrame input, InputBits pressed)
    {
        bool previous = Repeated(teamPrevious, 0);
        bool next = Repeated(teamNext, 1);
        bool add = Repeated(teamAdd, 2);
        bool subtract = Repeated(teamSubtract, 3);
        if ((pressed & selectCancel) != 0) Cancel();
        else if (previous || next) MoveTeam(previous ? -1 : 1);
        else if (add || subtract) AdjustTeam(add ? 1 : -1);
        else if ((pressed & teamDone) != 0) ConfirmTeam();

        bool Repeated(InputBits mask, int column) =>
            Repeat(input.Player1, mask, ref teamHeld[0, column]) |
            Repeat(input.Player2, mask, ref teamHeld[1, column]);
    }

    private void AdvanceRecordedCooperativeRoster(TwoPlayerInputFrame input, InputBits first, InputBits second)
    {
        foreach (var member in cooperativeTeams[0]!.Members)
        {
            if (!CooperativeTurn(member)) continue;
            InputBits pressed = member.CooperativeController == 1 ? first : second;
            if (!member.InPalette && (pressed & selectCancel) != 0)
            {
                Cancel();
                return;
            }
            member.HandleRecordedPress(pressed);
        }
        AdvanceCooperativeRoster(0, input);
    }

    private void AdvanceCooperativeRoster(int index, TwoPlayerInputFrame input)
    {
        var team = cooperativeTeams[index]!;
        var members = team.Members;
        foreach (var member in members)
        {
            bool active = CooperativeTurn(member);
            member.SetVisible(active || member.Picked is not null);
            if (!active) member.AdvanceVisuals();
            else
            {
                var buttons = member.CooperativeController switch
                {
                    1 => input.Player1,
                    2 => input.Player2,
                    _ => devices.SampleMenuPlayer(member.CooperativeController).Buttons,
                };
                member.Advance(buttons);
            }
        }
        if (roster.Layout.CooperativeQueue)
            team.PortraitController = (team.NextMember ?? members[^1]).CooperativeController;
        UpdateCooperativePortraits(team);
        if (IsCooperativeCampaign && team.NextMember is null) BeginTeamSelection(2);
    }

    private void UpdateCooperativePortraits(CooperativeTeam team)
    {
        foreach (var member in team.Members)
            member.SetPortraitPriority(member.CooperativeController == team.PortraitController);
        if (!IsVersusCoop) return;

        // A single name follows the most recently opened member slot, independently of portrait focus.
        int visibleCount = roster.Layout.GetPlayer(team.Members[0].Number).NameCount;
        var lastVisible = team.Members.LastOrDefault(member => member.Picked is not null || CooperativeTurn(member));
        var completedCells = new HashSet<RosterPosition>();
        for (int index = 0; index < team.Members.Length; index++)
        {
            var member = team.Members[index];
            member.SetNameVisible(visibleCount == 1 ? member == lastVisible : index < visibleCount);
            member.SetDoneCursorVisible(member.Picked is not { } pick || completedCells.Add(pick.Cell));
        }
    }

    private TeamMode SelectedFormat(int index) => cooperativeTeams[index]?.Mode ?? sides[index].TeamMode;

    private IReadOnlyList<Pick> TeamPicks(int index) => cooperativeTeams[index] is { } team
        ? team.Members.SelectMany(member => member.Picks).ToArray()
        : sides[index].Picks;

    private bool TeamComplete(int index) => cooperativeTeams[index] is { } team
        ? team.NextMember is null
        : sides[index].Picked is not null;

    private void LaunchCampaign()
    {
        launchCampaign!(new(SelectedFormat(0), Array.AsReadOnly(TeamPicks(0).ToArray()),
            sides[1].TeamMode, sides[1].TeamSize, pickedStage, stages));
    }
}

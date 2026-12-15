using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Services.Ordering.Stages;
using Code = OpenOrderSystem.Core.Services.Ordering.Stages.OrderStageChainProblemCode;

namespace OpenOrderSystem.Core.Tests.Services.Ordering;

public sealed class OrderStageChainRulesTests
{
    private static readonly OrderStageHeader Main = new() { Name = "Pickup" };
    private static readonly OrderStageHeader Shadow = new() { Name = "Board", ShadowOfHeaderId = Main.Id };

    /// <summary>A properly linked chain of new stages with the given names, first initial, last terminal.</summary>
    private static List<OrderStage> Chain(OrderStageHeader header, params string[] names)
    {
        var stages = names.Select(n => new OrderStage { Name = n, HeaderId = header.Id }).ToList();
        for (var i = 0; i < stages.Count; i++)
        {
            stages[i].PreviousStageId = i > 0 ? stages[i - 1].Id : null;
            stages[i].NextStageId = i < stages.Count - 1 ? stages[i + 1].Id : null;
        }
        if (stages.Count > 0)
        {
            stages[0].Flags |= OrderStageFlags.IsInitial;
            stages[^1].Flags |= OrderStageFlags.IsTerminal;
        }
        return stages;
    }

    private static IEnumerable<Code> Codes(IReadOnlyList<OrderStageChainProblem> problems) => problems.Select(p => p.Code);

    private static string[] Names(int count) => Enumerable.Range(1, count).Select(i => $"Stage {i}").ToArray();

    [Theory]
    [InlineData(2)]
    [InlineData(6)]
    public void Main_chain_of_2_to_6_stages_is_valid(int count)
        => Assert.Empty(OrderStageChainRules.Check(Main, Chain(Main, Names(count))));

    [Fact]
    public void Main_chain_of_one_stage_is_too_short()
    {
        var stage = new OrderStage { Name = "Only", HeaderId = Main.Id, Flags = OrderStageFlags.IsInitial | OrderStageFlags.IsTerminal };
        var codes = Codes(OrderStageChainRules.Check(Main, [stage]));
        Assert.Contains(Code.TooFewStages, codes);
        Assert.Contains(Code.InitialIsTerminal, codes);
    }

    [Fact]
    public void Main_chain_of_7_stages_is_too_long()
        => Assert.Contains(Code.TooManyStages, Codes(OrderStageChainRules.Check(Main, Chain(Main, Names(7)))));

    [Fact]
    public void Two_initial_stages_are_rejected()
    {
        var stages = Chain(Main, "A", "B", "C");
        stages[1].Flags |= OrderStageFlags.IsInitial;
        Assert.Contains(Code.InitialStageCount, Codes(OrderStageChainRules.Check(Main, stages)));
    }

    [Fact]
    public void Missing_terminal_stage_is_rejected()
    {
        var stages = Chain(Main, "A", "B");
        stages[1].Flags = OrderStageFlags.None;
        Assert.Contains(Code.TerminalStageCount, Codes(OrderStageChainRules.Check(Main, stages)));
    }

    [Fact]
    public void One_way_link_is_rejected()
    {
        var stages = Chain(Main, "A", "B", "C");
        stages[2].PreviousStageId = stages[0].Id;
        Assert.Contains(Code.BrokenLink, Codes(OrderStageChainRules.Check(Main, stages)));
    }

    [Fact]
    public void Link_out_of_the_chain_is_rejected()
    {
        var stages = Chain(Main, "A", "B");
        stages[1].PreviousStageId = Guid.NewGuid();
        Assert.Contains(Code.BrokenLink, Codes(OrderStageChainRules.Check(Main, stages)));
    }

    [Fact]
    public void Stage_cut_off_from_the_path_is_rejected()
    {
        // A ⇄ B is the whole path; C ⇄ D link to each other but nothing reaches them.
        var stages = Chain(Main, "A", "B");
        var loose = Chain(Main, "C", "D");
        loose[0].Flags = OrderStageFlags.None;
        stages[1].Flags = OrderStageFlags.None;
        stages.AddRange(loose);
        Assert.Equal([Code.NotOnePath], Codes(OrderStageChainRules.Check(Main, stages)));
    }

    [Fact]
    public void Blank_and_duplicate_names_are_rejected()
    {
        var codes = Codes(OrderStageChainRules.Check(Main, Chain(Main, " ", "Ready", "ready ")));
        Assert.Contains(Code.BlankName, codes);
        Assert.Contains(Code.DuplicateName, codes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Auto_advance_must_be_positive(int minutes)
    {
        var stages = Chain(Main, "A", "B");
        stages[0].AutoCompleteTime = minutes;
        Assert.Equal([Code.InvalidAutoAdvance], Codes(OrderStageChainRules.Check(Main, stages)));
    }

    [Fact]
    public void Terminal_stage_can_not_auto_advance()
    {
        var stages = Chain(Main, "A", "B");
        stages[1].AutoCompleteTime = 5;
        Assert.Equal([Code.InvalidAutoAdvance], Codes(OrderStageChainRules.Check(Main, stages)));
    }

    [Fact]
    public void Main_stage_can_not_have_an_anchor()
    {
        var stages = Chain(Main, "A", "B");
        stages[0].ShadowAnchorStageId = stages[1].Id;
        Assert.Equal([Code.AnchorOnMainChain], Codes(OrderStageChainRules.Check(Main, stages)));
    }

    /// <summary>Main: Received, Prep, Cook, Ready, Done. Shadow anchors given as main stage names, in shadow order.</summary>
    private static (List<OrderStage> main, List<OrderStage> shadow) Shadowed(params string?[] anchors)
    {
        var main = Chain(Main, "Received", "Prep", "Cook", "Ready", "Done");
        var shadow = Chain(Shadow, anchors.Select((_, i) => $"Shadow {i}").ToArray());
        for (var i = 0; i < anchors.Length; i++)
            shadow[i].ShadowAnchorStageId = main.SingleOrDefault(s => s.Name == anchors[i])?.Id;
        return (main, shadow);
    }

    private static IEnumerable<Code> CheckShadow(List<OrderStage> main, List<OrderStage> shadow)
        => Codes(OrderStageChainRules.Check(Shadow, shadow, Main, main));

    [Fact]
    public void Shadow_rolling_up_the_main_chain_is_valid()
    {
        var (main, shadow) = Shadowed("Cook", "Ready", "Done");
        Assert.Empty(CheckShadow(main, shadow));
    }

    [Fact]
    public void Shadow_as_long_as_its_main_chain_is_valid()
    {
        var (main, shadow) = Shadowed("Received", "Prep", "Cook", "Ready", "Done");
        Assert.Empty(CheckShadow(main, shadow));
    }

    [Fact]
    public void Shadow_longer_than_its_main_chain_is_rejected()
    {
        var main = Chain(Main, "Received", "Done");
        var shadow = Chain(Shadow, "A", "B", "C");
        shadow[0].ShadowAnchorStageId = main[0].Id;
        shadow[1].ShadowAnchorStageId = main[1].Id;
        shadow[2].ShadowAnchorStageId = main[1].Id;
        Assert.Contains(Code.TooManyStages, CheckShadow(main, shadow));
    }

    [Fact]
    public void Shadow_must_cover_the_main_terminal_stage()
    {
        var (main, shadow) = Shadowed("Prep", "Ready");
        Assert.Equal([Code.TerminalNotCovered], CheckShadow(main, shadow));
    }

    [Fact]
    public void Shadow_anchors_must_follow_main_chain_order()
    {
        var (main, shadow) = Shadowed("Ready", "Prep", "Done");
        Assert.Equal([Code.AnchorsOutOfOrder], CheckShadow(main, shadow));
    }

    [Fact]
    public void Shadow_anchors_must_be_distinct()
    {
        var (main, shadow) = Shadowed("Ready", "Ready", "Done");
        Assert.Contains(Code.DuplicateAnchor, CheckShadow(main, shadow));
    }

    [Fact]
    public void Shadow_stage_needs_an_anchor_on_its_main_chain()
    {
        var (main, shadow) = Shadowed(null, "Done");
        Assert.Contains(Code.MissingAnchor, CheckShadow(main, shadow));

        shadow[0].ShadowAnchorStageId = Guid.NewGuid();
        Assert.Contains(Code.AnchorNotOnMainChain, CheckShadow(main, shadow));
    }

    [Fact]
    public void Shadow_of_a_missing_or_shadow_chain_is_rejected()
    {
        var shadow = Chain(Shadow, "A", "B");
        Assert.Equal([Code.MainChainMissing], Codes(OrderStageChainRules.Check(Shadow, shadow)));

        var shadowOfShadow = new OrderStageHeader { Name = "Nested", ShadowOfHeaderId = Shadow.Id };
        Assert.Equal([Code.ShadowOfShadow], Codes(OrderStageChainRules.Check(shadowOfShadow, shadow, Shadow, [])));
    }
}

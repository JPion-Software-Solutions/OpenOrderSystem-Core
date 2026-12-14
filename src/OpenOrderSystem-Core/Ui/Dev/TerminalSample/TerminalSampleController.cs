using Microsoft.AspNetCore.Mvc;
using OpenOrderSystem.Core.Services.Ordering;
using OpenOrderSystem.Core.Services.UI.Terminal;
using OpenOrderSystem.Core.Ui.Staff.Terminal.Models;

namespace OpenOrderSystem.Core.Ui.Dev.TerminalSample;

/// <summary>
/// A development-only page for checking the terminal's layout: <c>/dev/terminalsample</c> renders the real terminal
/// view (<c>Ui/Staff/Terminal/Index.cshtml</c>) on random sample orders, without signing in or setting up a terminal.
/// Reload for a different mix; useful for spotting layout regressions as the view changes. Outside the Development
/// environment it returns 404.
/// </summary>
/// <remarks>
/// <c>?orientation=Portrait</c> and <c>?header=false</c> change the layout, and <c>?stages=</c> (2 to 6, terminal
/// stage included) the number of stages.
/// </remarks>
[OosUiActiveMode("run_oos")]
public class TerminalSampleController(IWebHostEnvironment env) : Controller
{
    private static readonly string[] MenuItems =
    [
        "Cheeseburger", "Chicken Sandwich", "Pepperoni Pizza", "Caesar Salad", "Fish Tacos",
        "French Fries", "Onion Rings", "Chicken Wings", "Grilled Cheese", "Chocolate Shake"
    ];

    private static readonly string[] Customers =
    [
        "Jane J.", "Fred F.", "Johnny B.", "George J.", "Barney R.",
        "Yogi B.", "Shaggy R.", "Velma D.", "Betty R.", "Judy J."
    ];

    /// <summary>Sample stages, in chain order; the last is the terminal stage.</summary>
    private static readonly (string Name, double Hue)[] SampleStages =
    [
        ("Received", 250), ("Preparing", 75), ("Baking", 30), ("Boxing", 200), ("Ready", 145)
    ];

    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult Index(
        TerminalOrientation orientation = TerminalOrientation.Landscape,
        bool header = true,
        int stages = 4)
    {
        if (!env.IsDevelopment())
            return NotFound();

        stages = Math.Clamp(stages, 2, 6);
        var now = DateTimeOffset.Now;

        // The working stages, then the terminal one.
        var working = SampleStages.Take(stages - 1).ToList();
        var stageViews = working
            .Select((s, i) => new TerminalStageView(
                Guid.NewGuid(), s.Name, IsInitial: i == 0, IsTerminal: false, IsCollapsed: false,
                PlaysAudibleSound: i == 0, StageHue.ToCss(s.Hue),
                // Some stages empty, to check how an empty stage looks.
                Random.Shared.Next(100) > 40 ? RandomCards(Random.Shared.Next(16), now) : []))
            .Append(new TerminalStageView(
                Guid.NewGuid(), "Picked up", IsInitial: false, IsTerminal: true, IsCollapsed: true,
                PlaysAudibleSound: false, StageHue.ToCss(328), RandomCards(Random.Shared.Next(8, 17), now)))
            .ToList();

        var config = new TerminalConfig
        {
            ChainId = Guid.Empty,
            Layout = new TerminalLayout(orientation, header),
            DefaultPrinterId = Guid.CreateVersion7()
        };

        var model = new TerminalPageModel(
            TerminalMode.Unenrolled, config, "Kitchen", IsShadowChain: false, stageViews, ActionsAllowed: true,
            header ? RandomQueue(now) : null,
            OrderingConfigKeys.DefaultTickIntervalSeconds);

        return View("/Ui/Staff/Terminal/Index.cshtml", model);
    }

    private static List<TerminalOrderCard> RandomCards(int count, DateTimeOffset now) =>
        Enumerable.Range(0, count).Select(_ => RandomCard(now)).ToList();

    private static TerminalOrderCard RandomCard(DateTimeOffset now)
    {
        var lines = Enumerable.Range(0, Random.Shared.Next(1, 4))
            .Select(_ =>
            {
                var roll = Random.Shared.Next(100);
                List<string> changes = roll < 10 ? ["No onions"] : roll < 20 ? ["Add bacon", "No pickles"] : [];
                roll = Random.Shared.Next(100);
                var comment = roll < 10 ? "Extra sauce on the side" : roll < 15 ? "Allergy: peanuts" : null;
                return new TerminalOrderLine(
                    Random.Shared.Next(1, 4), MenuItems[Random.Shared.Next(MenuItems.Length)], changes, comment);
            })
            .ToList();

        var roll = Random.Shared.Next(100);
        var orderComment = roll < 15 ? "Please call when ready." : roll < 25 ? "Running about 10 minutes late." : null;
        var due = now.Date.AddHours(Random.Shared.Next(11, 20)).AddMinutes(Random.Shared.Next(0, 12) * 5);

        return new TerminalOrderCard(
            Guid.NewGuid(),
            Random.Shared.Next(100_000_000),
            Random.Shared.Next(10) == 0 ? null : Customers[Random.Shared.Next(Customers.Length)],
            new DateTimeOffset(due, now.Offset),
            Random.Shared.Next(2) == 0 ? "Online" : "Counter",
            // Entered its stage up to 20 minutes ago.
            now.AddSeconds(-Random.Shared.Next(20 * 60)),
            Random.Shared.Next(4) == 0 ? now.AddSeconds(Random.Shared.Next(30, 10 * 60)) : null,
            lines,
            orderComment);
    }

    /// <summary>Queued orders over the next eight 15-minute slots of 4, promoted 20 minutes before pickup.</summary>
    private static TerminalQueueView RandomQueue(DateTimeOffset now)
    {
        const int slotMinutes = 15, capacity = 4, leadMinutes = 20, slotsShown = 8;

        // The first slot still in the queue: anything due within the lead time has already been promoted.
        var earliest = now.AddMinutes(leadMinutes);
        var firstSlot = new DateTimeOffset(earliest.Date, earliest.Offset)
            .AddMinutes((Math.Floor(earliest.TimeOfDay.TotalMinutes / slotMinutes) + 1) * slotMinutes);

        var counts = Enumerable.Range(0, slotsShown).Select(_ => Random.Shared.Next(capacity + 1)).ToList();
        var nextIndex = counts.FindIndex(c => c > 0);
        var slots = counts
            .Select((queued, i) => new TerminalQueueSlot(firstSlot.AddMinutes(i * slotMinutes), queued, capacity, i == nextIndex))
            .ToList();

        DateTimeOffset? nextDrop = nextIndex < 0 ? null : slots[nextIndex].Time.AddMinutes(-leadMinutes);
        return new TerminalQueueView(counts.Sum(), nextDrop, slots);
    }
}

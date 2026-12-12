using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling.Sizing;

namespace Cdwm.Core.Tests.Sizing;

public class PlacementGateTests
{
    private static readonly WindowId A = new(0x10);
    private static readonly WindowId B = new(0x20);
    private static readonly Rect Slot = new(8, 8, 952, 1064);

    private static Dictionary<WindowId, Rect> Want(WindowId w, Rect r) => new() { [w] = r };

    [Fact]
    public void A_window_within_one_pixel_of_its_slot_is_not_written_but_two_pixels_off_is()
    {
        var gate = new PlacementGate();
        var oneShort = new Rect(9, 7, 951, 1065);
        var twoOff = new Rect(8, 8, 950, 1064);

        var places = gate.Decide(new Dictionary<WindowId, Rect> { [A] = Slot, [B] = Slot },
            w => w == A ? oneShort : twoOff);

        Assert.Equal([new Place(B, Slot)], places);
    }

    [Fact]
    public void A_window_in_place_clears_its_refusal()
    {
        var gate = new PlacementGate();
        var stuck = new Rect(8, 8, 1200, 1064);
        gate.Decide(Want(A, Slot), _ => new Rect(0, 0, 100, 100));
        gate.NoteObserved(A, stuck);
        gate.NoteObserved(A, stuck);

        gate.Decide(Want(A, Slot), _ => Slot with { Width = Slot.Width - 1 });

        Assert.Equal([new Place(A, Slot)], gate.Decide(Want(A, Slot), _ => stuck));
    }

    [Fact]
    public void A_refused_rect_is_not_asked_again_at_the_same_position_until_the_window_moves()
    {
        var gate = new PlacementGate();
        var stuck = new Rect(8, 8, 1200, 1064);
        var moved = new Rect(300, 40, 1200, 1064);

        Assert.Single(gate.Decide(Want(A, Slot), _ => new Rect(0, 0, 640, 480)));
        gate.NoteObserved(A, stuck);
        Assert.Single(gate.Decide(Want(A, Slot), _ => stuck));
        gate.NoteObserved(A, stuck);

        Assert.Empty(gate.Decide(Want(A, Slot), _ => stuck));
        var other = Slot with { Width = 900 };
        Assert.Equal([new Place(A, other)], gate.Decide(Want(A, other), _ => stuck));
        Assert.Empty(gate.Decide(Want(A, Slot), _ => stuck));

        gate.NoteObserved(A, moved);
        Assert.Equal([new Place(A, Slot)], gate.Decide(Want(A, Slot), _ => moved));
    }

    [Fact]
    public void A_pulled_window_is_not_asked_for_its_slot_while_it_stays_where_it_was_put()
    {
        var gate = new PlacementGate();
        var pulled = new Rect(712, 8, 1200, 1064);
        gate.Decide(Want(A, Slot), _ => new Rect(1500, 8, 1200, 1064));

        gate.NotePulled(A, pulled);

        Assert.True(gate.IsPulledAt(A, pulled));
        Assert.Empty(gate.Decide(Want(A, Slot), _ => pulled));
        Assert.Equal([new Place(A, Slot)], gate.Decide(Want(A, Slot), _ => pulled with { X = 600 }));
        Assert.False(gate.IsPulledAt(A, pulled));
    }

    [Fact]
    public void Three_clamp_passes_of_one_action_write_each_window_once_with_its_final_rect()
    {
        var gate = new PlacementGate();
        var batch = new PlacementBatch();
        var final = Slot with { Width = 700 };
        batch.Want(A, Slot);
        batch.Want(B, new Rect(968, 8, 944, 1064));
        batch.Want(A, Slot with { Width = 800 });
        batch.Want(B, new Rect(768, 8, 1144, 1064));
        batch.Want(A, final);
        batch.Want(B, Slot);

        var places = gate.Decide(batch, w => w == A ? Slot : new Rect(0, 0, 10, 10));

        Assert.Equal([new Place(A, final), new Place(B, Slot)], places);
        Assert.Equal(final, gate.Applied(A));
    }

    [Fact]
    public void Drift_is_a_move_or_growth_beyond_two_pixels_but_not_a_shrink()
    {
        Assert.False(PlacementGate.Drifted(Slot with { X = 10, Width = 954 }, Slot));
        Assert.True(PlacementGate.Drifted(Slot with { Y = 11 }, Slot));
        Assert.True(PlacementGate.Drifted(Slot with { Height = 1067 }, Slot));
        Assert.False(PlacementGate.Drifted(Slot with { Width = 600 }, Slot));
    }

    [Fact]
    public void Removing_a_window_forgets_its_refusal()
    {
        var gate = new PlacementGate();
        var stuck = new Rect(8, 8, 1200, 1064);
        gate.Decide(Want(A, Slot), _ => stuck);
        gate.NoteObserved(A, stuck);
        gate.NoteObserved(A, stuck);

        gate.Remove(A);

        Assert.Null(gate.Applied(A));
        Assert.Single(gate.Decide(Want(A, Slot), _ => stuck));
    }
}

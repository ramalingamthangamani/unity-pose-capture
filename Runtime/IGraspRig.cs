using UnityEngine;

namespace GraspKit
{
    /// <summary>
    /// Everything the recorder needs from a rig, and the ONLY thing it knows about one: where a
    /// hand is and how its fingers are curled, two buttons, a way to stop a hand grabbing, and a
    /// way to buzz a controller.
    ///
    /// <b>This is the seam that keeps the recorder framework-free.</b> An adapter for a rig
    /// implements it on a component; the recorder finds that component and asks. Taking the kit
    /// to a rig it has no adapter for means writing this one interface and a grab transformer
    /// beside it — see the README.
    /// </summary>
    public interface IGraspRig
    {
        /// <summary>
        /// Names the hand skeleton in use, so a finger shape is only ever replayed onto the
        /// skeleton it was recorded on.
        /// </summary>
        string SkeletonId { get; }

        /// <summary>The two hands' anatomical axes, in each hand's own space.</summary>
        bool TryGetHandAxes(out GraspHandAxes left, out GraspHandAxes right);

        /// <summary>
        /// Where a hand's wrist is drawn right now and how its fingers are curled. False — with
        /// the reason, in words a person in a headset can act on — when the hand cannot be read.
        ///
        /// ⚠ The wrist is the one the wearer SEES. They line the hand up against the tool by
        /// eye, so the measurement has to be of what the eye was looking at.
        /// </summary>
        bool TryReadHand(GraspHand hand, out Pose wristWorld, GraspHandShape shape,
                         out string whyNot);

        /// <summary>True while the chord that switches recording on and off is held.</summary>
        bool IsToggleChordHeld { get; }

        /// <summary>True while that hand's record button is held.</summary>
        bool IsRecordButtonHeld(GraspHand hand);

        /// <summary>What the record button is called on that hand, for the prompt.</summary>
        string RecordButtonName(GraspHand hand);

        /// <summary>What the toggle chord is called, for the prompt.</summary>
        string ToggleChordName { get; }

        /// <summary>
        /// Stop a hand being able to grab, or let it again. The hand being recorded closes its
        /// fingers with the same control that would otherwise grab the tool out of the other
        /// hand, so while a take is being lined up it must not be able to.
        /// </summary>
        void SetGrabSuspended(GraspHand hand, bool suspended);

        /// <summary>Buzz a controller: 0–1 strength, for so many seconds.</summary>
        void Buzz(GraspHand hand, float strength, float seconds);

        /// <summary>
        /// What the rig can see right now, in one line: which controllers answer and which
        /// hands are drawn. The recorder prints it once, shortly after start-up, because a
        /// recorder that cannot hear a button is otherwise indistinguishable from one that is
        /// not running.
        /// </summary>
        string DescribeStatus();
    }
}

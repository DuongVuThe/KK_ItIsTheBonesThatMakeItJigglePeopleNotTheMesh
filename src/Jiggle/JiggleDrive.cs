// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Jiggle
{
    /// <summary>
    /// Where the jiggle gets its energy from.
    ///
    /// Motion mode differentiates the driver bone's position, which needs no setup but is only as
    /// good as the signal: a body moved through IK and constraints can accelerate in ways that are
    /// noisy, weak, or smeared across several frames, and the strength of the result then depends
    /// on how fast that particular scene happens to move.
    ///
    /// Timeline mode instead reads the curve you already animated and finds the moment of contact
    /// in it - hysteresis against an estimated stroke
    /// rather than a fixed threshold - then hits the springs with a clean impulse at exactly that
    /// instant. The timing comes from the animation itself, so it holds regardless of speed.
    /// </summary>
    internal class JiggleDrive
    {
        internal enum Mode
        {
            Motion,     // differentiate the driver bone
            Impact,     // impulses at detected contacts
            Both,

            /// <summary>Hits from outside, played as a formula of the time (HitSource). New characters start here.</summary>
            Hits,
        }

        public Mode DriveMode = Mode.Hits;

        // --- Timeline reference ---

        /// <summary>
        /// Timeline's runtime handle for the chosen curve. Good within a session, worthless
        /// between them - it is a hash that includes the object's runtime identity, so a reloaded
        /// scene never produces the same number.
        /// </summary>
        public int ReferenceKey;

        /// <summary>
        /// What the curve IS, rather than which object happens to represent it right now: the
        /// Studio object it belongs to, plus the owner and id Timeline files it under. All three
        /// survive a save, which the handle above does not - that is why a reloaded scene kept
        /// every slider but forgot which keyframe was being tracked.
        /// </summary>
        public int ReferenceObjectKey = -1;
        public string ReferenceOwner = "";
        public string ReferenceId = "";
        public string ReferenceLabel = "";

        public float ApexTime;

        /// <summary>Records everything needed to find this curve again after a reload.</summary>
        public void SetReference(global::Timeline.Interpolable interpolable)
        {
            if (interpolable == null) return;

            ReferenceKey = interpolable.GetHashCode();
            ReferenceOwner = interpolable.owner ?? "";
            ReferenceId = interpolable.id ?? "";
            ReferenceLabel = string.IsNullOrEmpty(interpolable.alias)
                ? interpolable.name : interpolable.alias;
            ReferenceObjectKey = StudioKeyOf(interpolable.oci);
        }

        /// <summary>
        /// Finds the curve again after a reload, and re-runs detection.
        ///
        /// Matching is by owner, id and owning object. The label is deliberately not part of it:
        /// aliases are renamed freely and two objects often share one, which is what made
        /// name-based selection unusable.
        /// </summary>
        public bool Reacquire() => Reacquire(out _);

        /// <param name="why">Why it failed, for a log line that is worth reading.</param>
        public bool Reacquire(out string why)
        {
            why = null;

            if (!TimelineAccess.Installed) { why = "Timeline is not installed"; return false; }
            if (string.IsNullOrEmpty(ReferenceOwner) && string.IsNullOrEmpty(ReferenceId))
            {
                why = "this drive has no saved reference owner or id";
                return false;
            }

            foreach (var info in TimelineAccess.ListInterpolables())
            {
                var i = info.Interpolable;
                if (i == null || !info.IsVector) continue;
                if (i.owner != ReferenceOwner || i.id != ReferenceId) continue;
                if (ReferenceObjectKey >= 0 && StudioKeyOf(i.oci) != ReferenceObjectKey) continue;

                ReferenceKey = i.GetHashCode();
                ReferenceLabel = string.IsNullOrEmpty(i.alias) ? i.name : i.alias;
                Detect();
                return true;
            }

            why = $"no vector curve '{ReferenceOwner}/{ReferenceId}'" +
                  (ReferenceObjectKey >= 0 ? $" on studio object {ReferenceObjectKey}" : "") +
                  $" among {TimelineAccess.ListInterpolables().Count} interpolable(s)";
            return false;
        }

        internal static int StudioKeyOf(Studio.ObjectCtrlInfo oci)
        {
            var studio = Singleton<Studio.Studio>.Instance;
            if (oci == null || studio?.dicObjectCtrl == null) return -1;
            foreach (var kv in studio.dicObjectCtrl)
                if (kv.Value == oci) return kv.Key;
            return -1;
        }

        public float MinPullOut = 0.2f;
        public float MinPushIn = 0.8f;
        public float Offset;

        /// <summary>How hard each contact kicks the springs.</summary>
        public float ImpulseStrength = 1f;

        public readonly List<float> Contacts = new List<float>();
        public string Note = "";
        public int Axis;

        private float _lastPlayback = -1f;

        /// <summary>
        /// Re-runs detection over the chosen curve. Cheap enough to do on demand, and deliberately
        /// not automatic: the contact list is what the whole mode depends on, so it should change
        /// only when you ask it to.
        /// </summary>
        public void Detect()
        {
            Contacts.Clear();
            Note = "";

            if (!TimelineAccess.Installed) { Note = "Timeline is not installed."; return; }

            var reference = TimelineAccess.ListInterpolables()
                .FirstOrDefault(i => i.Interpolable.GetHashCode() == ReferenceKey && i.IsVector);
            if (reference == null) { Note = "Pick a reference movement."; return; }

            var samples = TimelineAccess.ReadSamples(reference.Interpolable);
            if (samples.Count < 2) { Note = "That curve has too few keyframes."; return; }

            if (!TimelineAccess.TryValueAt(reference.Interpolable, ApexTime, out Vector3 apex))
            {
                Note = "Could not read the curve at the apex time.";
                return;
            }

            Axis = ContactFinder.MainAxis(samples);
            foreach (float t in ContactFinder.Find(samples, Axis, apex[Axis], MinPushIn, MinPullOut)) Contacts.Add(t + Offset);
            Note = Contacts.Count > 0 ? Contacts.Count + " contacts found." : "No contacts found. Is the impact key at the deepest point? If so, lower Push in.";

            JigglePlugin.Log.LogInfo(
                $"Jiggle impacts: {Contacts.Count} on axis " +
                (Axis == 0 ? "X" : Axis == 1 ? "Y" : "Z") + $" from '{ReferenceLabel}'.");
        }

        /// <summary>
        /// Contacts crossed since the last call.
        ///
        /// Driven by playback time rather than by counting frames, so a dropped frame does not
        /// swallow an impact and scrubbing does not fire a burst of them.
        /// </summary>
        public bool Crossed(float playbackTime, out int count)
        {
            count = 0;
            if (Contacts.Count == 0) { _lastPlayback = playbackTime; return false; }

            float previous = _lastPlayback;
            _lastPlayback = playbackTime;

            if (previous < 0f) return false;

            // Scrubbed backwards or jumped: start fresh rather than firing everything in between.
            if (playbackTime < previous || playbackTime - previous > 0.5f) return false;

            foreach (float t in Contacts)
                if (t > previous && t <= playbackTime) count++;

            return count > 0;
        }

        public void CopyFrom(JiggleDrive o)
        {
            DriveMode = o.DriveMode; ReferenceKey = o.ReferenceKey; ReferenceObjectKey = o.ReferenceObjectKey; ReferenceOwner = o.ReferenceOwner;
            ReferenceId = o.ReferenceId; ReferenceLabel = o.ReferenceLabel; ApexTime = o.ApexTime; MinPullOut = o.MinPullOut; MinPushIn = o.MinPushIn;
            Offset = o.Offset; ImpulseStrength = o.ImpulseStrength; Note = o.Note; Axis = o.Axis;
            Contacts.Clear();
            Contacts.AddRange(o.Contacts);
        }

        public void Rewind() => _lastPlayback = -1f;
    }
}

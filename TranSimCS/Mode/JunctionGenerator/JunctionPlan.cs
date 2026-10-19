using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using TranSimCS.Geometry;
using TranSimCS.Roads;
using TranSimCS.Roads.Node;

namespace TranSimCS.Mode.JunctionGenerator {
    public enum JunctionType {
        Intersection, Roundabout, DiamondInterchange, CloverleafInterchange
    }
    public enum JunctionLightMode {
        Auto, Always, Never
    }
    public class JunctionSettings {
        public JunctionType Type = JunctionType.Intersection;
        public int Arms = 4;
        public float Radius = 40f;
        public float RotationDeg = 0f;
        public int CirculationLanes = 2;
        public float UpperElevation = 6f;
        public float StubLength = 40f;
        public JunctionLightMode Lights = JunctionLightMode.Auto;
        public float PhaseDuration = 20f;
        public int LeftLanes = 1;
        public int RightLanes = 1;
        public float MedianWidth = 0f;
        public LaneSpec LaneSpec = LaneSpec.Default;
    }

    /// <summary>A planned road node. Position is the full 3D position; Y is the design grade elevation used for finish resolution.</summary>
    public sealed record PlannedNode(Vector3 Position, Vector3 Tangent, IReadOnlyList<LaneNode> Lanes, float Y) {
        public float Width => Lanes.Max(x => x.Bounds.Max) - Lanes.Min(x => x.Bounds.Min);
        public Vector3 Lateral {
            get {
                var lateral = new Vector3(Tangent.Z, 0, -Tangent.X);
                return lateral.LengthSquared() > 0 ? Vector3.Normalize(lateral) : lateral;
            }
        }
    }

    /// <summary>A planned connection from lanes[NodeA].lane LaneA to lanes[NodeB].lane LaneB. If OneWayAToB, direction is fixed A→B; otherwise it is resolved at build by the MiddlePosition sign rule.</summary>
    public sealed record PlannedLaneStrip(int NodeA, int LaneA, int NodeB, int LaneB, bool OneWayAToB, LaneSpec Spec, LaneFlags ExtraFlags);

    public enum FinishKind {
        FromSettings, StubEnd, Kerb, ElevatedWall, Deck
    }

    /// <summary>A road strip between the two END nodes; the builder resolves which halves face each other unless forced.
    /// Spline weights below 1 make the strip hug its chord instead of following the (shared) node tangents.</summary>
    public sealed record PlannedStrip(int NodeA, int NodeB, IReadOnlyList<PlannedLaneStrip> LaneStrips, FinishKind Finish,
        int? StubNode = null, NodeEnd? ForcedEndA = null, NodeEnd? ForcedEndB = null, float StartWeight = 1f, float EndWeight = 1f);

    public sealed record PlannedSection(int[] Nodes, FinishKind Finish, NodeEnd?[]? Ends = null);

    /// <summary>Per phase, the plan-node indices of arms whose arrival half-lanes get green.</summary>
    public sealed record LightPlan(int[] SectionIndex, int[][] PhaseArmNodeGroups, float Duration);

    public sealed record JunctionPlan(IReadOnlyList<PlannedNode> Nodes, IReadOnlyList<PlannedStrip> Strips, IReadOnlyList<PlannedSection> Sections, LightPlan? Lights, Vector3 Center) {
        public int[] ArmNodes { get; init; } = [];
    }

    public static class JunctionPlanner {
        public static JunctionPlan? Plan(JunctionSettings s, Vector3 center) {
            if (s.LeftLanes + s.RightLanes < 1) return null;
            if (!center.IsFinite()) return null;
            if (!float.IsFinite(s.Radius) || !float.IsFinite(s.RotationDeg) || !float.IsFinite(s.StubLength)
                || !float.IsFinite(s.UpperElevation) || !float.IsFinite(s.PhaseDuration) || !float.IsFinite(s.MedianWidth)) return null;
            if (s.Type == JunctionType.Intersection || s.Type == JunctionType.Roundabout) {
                if (s.Arms < 3 || s.Arms > 6) return null;
            }
            var plan = s.Type switch {
                JunctionType.Intersection => PlanIntersection(s, center),
                JunctionType.Roundabout => PlanRoundabout(s, center),
                JunctionType.DiamondInterchange => PlanInterchange(s, center, false),
                JunctionType.CloverleafInterchange => PlanInterchange(s, center, true),
                _ => null
            };
            if (plan == null) return null;
            foreach (var node in plan.Nodes) {
                if (!node.Position.IsFinite() || !node.Tangent.IsFinite() || !float.IsFinite(node.Y)) return null;
                foreach (var lane in node.Lanes)
                    if (!float.IsFinite(lane.CenterPos)) return null;
            }
            return plan;
        }

        private static Vector3 Dir(float radians) => new(MathF.Sin(radians), 0, MathF.Cos(radians));

        private static Vector3 PlanePoint(Vector3 center, float angle, float distance, float y) {
            var d = Dir(angle);
            return new(center.X + d.X * distance, y, center.Z + d.Z * distance);
        }

        /// <summary>Arm angles in ascending order: N=3: [90°,180°,270°], N=4: [0°,90°,180°,270°], N=5,6: i*360/N, all plus the rotation.</summary>
        private static float[] ArmAngles(int arms, float rot) {
            var result = new float[arms];
            if (arms == 3) {
                result[0] = MathF.PI / 2 + rot;
                result[1] = MathF.PI + rot;
                result[2] = 3 * MathF.PI / 2 + rot;
            } else if (arms == 4) {
                for (int i = 0; i < 4; i++) result[i] = i * MathF.PI / 2 + rot;
            } else {
                for (int i = 0; i < arms; i++) result[i] = i * MathF.Tau / arms + rot;
            }
            return result;
        }

        private static float WrapAngle(float radians) {
            radians = (radians + MathF.PI) % MathF.Tau;
            if (radians < 0) radians += MathF.Tau;
            return radians - MathF.PI;
        }

        private static List<LaneNode> MakeArmLanes(LaneSpec spec, int left, int right, float median) {
            var lanes = new List<LaneNode>(left + right);
            for (int i = 0; i < left + right; i++) {
                var pos = (i - left) * spec.Width + median * 0.5f * (i < left ? -1 : 1);
                lanes.Add(LaneNode.FromBounds(spec, new Interval<float>(pos, pos + spec.Width)));
            }
            lanes.Sort((a, b) => a.CenterPos.CompareTo(b.CenterPos));
            return lanes;
        }

        private static List<LaneNode> MakeRingLanes(LaneSpec spec, int count) {
            var lanes = new List<LaneNode>(count);
            for (int i = 0; i < count; i++) {
                var pos = -(count - 1) * spec.Width / 2 + i * spec.Width;
                lanes.Add(LaneNode.FromBounds(spec, new Interval<float>(pos, pos + spec.Width)));
            }
            return lanes;
        }

        private static List<LaneNode> CloneLanes(IEnumerable<LaneNode> source)
            => source.Select(x => x.WithGUID(Guid.NewGuid())).ToList();

        private static PlannedStrip TwoWayStrip(int a, int b, FinishKind finish, LaneSpec spec, int laneCount, int? stubNode = null) {
            var laneStrips = new List<PlannedLaneStrip>(laneCount);
            for (int k = 0; k < laneCount; k++)
                laneStrips.Add(new(a, k, b, k, false, spec, 0));
            return new(a, b, laneStrips, finish, stubNode);
        }

        private static int[][] LightGroups(int arms) {
            if (arms == 3) return [[0], [1], [2]];
            var groups = new List<int[]>();
            int half = arms / 2;
            for (int i = 0; i < half; i++) groups.Add([i, i + half]);
            for (int i = 2 * half; i < arms; i++) groups.Add([i]);
            return [.. groups];
        }

        private static JunctionPlan? PlanIntersection(JunctionSettings s, Vector3 center) {
            float rot = GeometryUtils.ToRadians(s.RotationDeg);
            float[] angles = ArmAngles(s.Arms, rot);
            int laneCount = s.LeftLanes + s.RightLanes;
            var armLanes = MakeArmLanes(s.LaneSpec, s.LeftLanes, s.RightLanes, s.MedianWidth);

            var nodes = new List<PlannedNode>();
            for (int i = 0; i < s.Arms; i++) {
                nodes.Add(new(PlanePoint(center, angles[i], s.Radius, center.Y), Dir(angles[i]), CloneLanes(armLanes), 0));
                nodes.Add(new(PlanePoint(center, angles[i], s.Radius + s.StubLength, center.Y), Dir(angles[i]), CloneLanes(armLanes), 0));
            }

            var strips = new List<PlannedStrip>();
            for (int i = 0; i < s.Arms; i++)
                strips.Add(TwoWayStrip(2 * i, 2 * i + 1, FinishKind.StubEnd, s.LaneSpec, laneCount, 2 * i + 1));

            //Arm-to-arm strips always attach the junction-facing (rear) halves at both ends
            for (int i = 0; i < s.Arms; i++) for (int j = i + 1; j < s.Arms; j++) {
                float rel = WrapAngle(angles[j] - angles[i]);
                var laneStrips = new List<PlannedLaneStrip>();
                if (MathF.Abs(rel) > 3 * MathF.PI / 4) {
                    //Through movements in both directions: every inbound lane rank continues, curbs to curbs
                    for (int k = 0; k < laneCount; k++) {
                        laneStrips.Add(new(i, k, j, laneCount - 1 - k, true, s.LaneSpec, 0));
                        laneStrips.Add(new(j, k, i, laneCount - 1 - k, true, s.LaneSpec, 0));
                    }
                } else {
                    //For rel in (0,π) i→j is a left turn and j→i a right turn; for rel in (-π,0) the reverse.
                    //Right turns enter from the curb ranks, left turns from the median ranks; arrival half-lanes
                    //mirror lateral positions, so curb rank r arrives at ascending index r and departs at n-1-r.
                    for (int r = 0; r < s.RightLanes; r++)
                        laneStrips.Add(rel > 0
                            ? new(j, r, i, laneCount - 1 - r, true, s.LaneSpec, 0)
                            : new(i, r, j, laneCount - 1 - r, true, s.LaneSpec, 0));
                    for (int v = 0; v < s.LeftLanes; v++)
                        laneStrips.Add(rel > 0
                            ? new(i, laneCount - 1 - v, j, v, true, s.LaneSpec, 0)
                            : new(j, laneCount - 1 - v, i, v, true, s.LaneSpec, 0));
                }
                strips.Add(new(i, j, laneStrips, FinishKind.Kerb, null, NodeEnd.Backward, NodeEnd.Backward));
            }

            //Arm nodes sit at even plan indices, their stubs at odd ones
            int[] armNodes = [.. Enumerable.Range(0, s.Arms).Select(i => 2 * i)];
            var sections = new List<PlannedSection> {
                new(armNodes, FinishKind.Kerb, [.. armNodes.Select(_ => (NodeEnd?)NodeEnd.Backward)])
            };
            LightPlan? lights = null;
            if (s.Lights != JunctionLightMode.Never)
                lights = new([0], [.. LightGroups(s.Arms).Select(g => g.Select(rank => armNodes[rank]).ToArray())], s.PhaseDuration);
            return new JunctionPlan(nodes, strips, sections, lights, center) { ArmNodes = armNodes };
        }

        private static JunctionPlan? PlanRoundabout(JunctionSettings s, Vector3 center) {
            float rot = GeometryUtils.ToRadians(s.RotationDeg);
            float[] angles = ArmAngles(s.Arms, rot);
            float band = s.CirculationLanes * s.LaneSpec.Width;
            float delta = (band / 2 + 7) / s.Radius;
            float forkRadius = s.Radius + band / 2 + 10;
            int n = s.LeftLanes + s.RightLanes;
            int c = s.CirculationLanes;
            var ringLanes = MakeRingLanes(s.LaneSpec, c);
            var armLanes = MakeArmLanes(s.LaneSpec, s.LeftLanes, s.RightLanes, s.MedianWidth);

            //Nodes: 0..N-1 R_in, N..2N-1 R_out, 2N..3N-1 fork, 3N..4N-1 stub
            var nodes = new List<PlannedNode>(4 * s.Arms);
            for (int i = 0; i < s.Arms; i++)
                nodes.Add(new(PlanePoint(center, angles[i] - delta, s.Radius, center.Y), Dir(angles[i] + MathF.PI / 2), CloneLanes(ringLanes), 0));
            for (int i = 0; i < s.Arms; i++)
                nodes.Add(new(PlanePoint(center, angles[i] + delta, s.Radius, center.Y), Dir(angles[i] + MathF.PI / 2), CloneLanes(ringLanes), 0));
            for (int i = 0; i < s.Arms; i++)
                nodes.Add(new(PlanePoint(center, angles[i], forkRadius, center.Y), Dir(angles[i]), CloneLanes(armLanes), 0));
            for (int i = 0; i < s.Arms; i++)
                nodes.Add(new(PlanePoint(center, angles[i], forkRadius + s.StubLength, center.Y), Dir(angles[i]), CloneLanes(armLanes), 0));

            var strips = new List<PlannedStrip>();
            //Stub strips: fork_i ↔ stub_i, 1:1 two-way
            for (int i = 0; i < s.Arms; i++)
                strips.Add(TwoWayStrip(2 * s.Arms + i, 3 * s.Arms + i, FinishKind.StubEnd, s.LaneSpec, n, 3 * s.Arms + i));

            //Short arc strips: R_in(i) → R_out(i), one-way across each arm mouth
            for (int i = 0; i < s.Arms; i++) {
                var mouthLanes = new List<PlannedLaneStrip>(c);
                for (int k = 0; k < c; k++)
                    mouthLanes.Add(new(i, k, s.Arms + i, k, true, s.LaneSpec, 0));
                strips.Add(new(i, s.Arms + i, mouthLanes, FinishKind.FromSettings));
            }

            //Arc strips: R_out(i) → R_in((i+1)%N), one-way A→B
            for (int i = 0; i < s.Arms; i++) {
                int next = (i + 1) % s.Arms;
                var laneStrips = new List<PlannedLaneStrip>(c);
                for (int k = 0; k < c; k++)
                    laneStrips.Add(new(s.Arms + i, k, next, k, true, s.LaneSpec, 0));
                strips.Add(new(s.Arms + i, next, laneStrips, FinishKind.FromSettings));
            }

            //Entry branch: fork_i → R_in(i), one-way, yield. Every entry lane feeds the outermost ring lanes.
            for (int i = 0; i < s.Arms; i++) {
                var laneStrips = new List<PlannedLaneStrip>();
                for (int r = 0; r < n; r++)
                    laneStrips.Add(new(2 * s.Arms + i, n - 1 - r, i, c - 1 - Math.Min(r, c - 1), true, s.LaneSpec, LaneFlags.Yield));
                strips.Add(new(2 * s.Arms + i, i, laneStrips, FinishKind.FromSettings, null, NodeEnd.Backward, NodeEnd.Forward));
            }

            //Exit branch: R_out(i) → fork_i, one-way. Exiting traffic comes from the outermost ring lanes.
            for (int i = 0; i < s.Arms; i++) {
                var laneStrips = new List<PlannedLaneStrip>();
                for (int r = 0; r < c; r++)
                    laneStrips.Add(new(s.Arms + i, c - 1 - r, 2 * s.Arms + i, n - 1 - Math.Min(r, n - 1), true, s.LaneSpec, 0));
                strips.Add(new(s.Arms + i, 2 * s.Arms + i, laneStrips, FinishKind.FromSettings, null, NodeEnd.Backward, NodeEnd.Backward));
            }

            //No sections: the mouth arcs above render as ordinary strips, keeping the ring continuous.
            //Node junction asphalt is not generated, but that is far less broken than gaps in the ring.
            return new JunctionPlan(nodes, strips, [], null, center);
        }

        private static JunctionPlan? PlanInterchange(JunctionSettings s, Vector3 center, bool cloverleaf) {
            float rot = GeometryUtils.ToRadians(s.RotationDeg);
            var u = Dir(rot);
            var v = Dir(rot + MathF.PI / 2);
            float l = s.Radius;
            float stub = s.StubLength;
            //The two levels must clear each other, even if the user drags the upper level to zero
            float yUpper = MathF.Max(6f, s.UpperElevation);
            int n = s.LeftLanes + s.RightLanes;
            var armLanes = MakeArmLanes(s.LaneSpec, s.LeftLanes, s.RightLanes, s.MedianWidth);

            //0 W_stub, 1 M1, 2 M2, 3 E_stub at the upper level; 4 S_stub, 5 Cs, 6 Cn, 7 N_stub at grade
            var nodes = new List<PlannedNode>(8) {
                new(new(center.X - u.X * (l + stub), yUpper, center.Z - u.Z * (l + stub)), u, CloneLanes(armLanes), yUpper),
                new(new(center.X - u.X * l, yUpper, center.Z - u.Z * l), u, CloneLanes(armLanes), yUpper),
                new(new(center.X + u.X * l, yUpper, center.Z + u.Z * l), u, CloneLanes(armLanes), yUpper),
                new(new(center.X + u.X * (l + stub), yUpper, center.Z + u.Z * (l + stub)), u, CloneLanes(armLanes), yUpper),
                new(new(center.X - v.X * (l + stub), 0, center.Z - v.Z * (l + stub)), v, CloneLanes(armLanes), 0),
                new(new(center.X - v.X * l, 0, center.Z - v.Z * l), v, CloneLanes(armLanes), 0),
                new(new(center.X + v.X * l, 0, center.Z + v.Z * l), v, CloneLanes(armLanes), 0),
                new(new(center.X + v.X * (l + stub), 0, center.Z + v.Z * (l + stub)), v, CloneLanes(armLanes), 0)
            };

            var strips = new List<PlannedStrip>();
            strips.Add(TwoWayStrip(0, 1, FinishKind.ElevatedWall, s.LaneSpec, n, 0));
            strips.Add(TwoWayStrip(1, 2, FinishKind.ElevatedWall, s.LaneSpec, n));
            strips.Add(TwoWayStrip(2, 3, FinishKind.ElevatedWall, s.LaneSpec, n, 3));
            strips.Add(TwoWayStrip(4, 5, FinishKind.FromSettings, s.LaneSpec, n));
            strips.Add(TwoWayStrip(5, 6, FinishKind.FromSettings, s.LaneSpec, n));
            strips.Add(TwoWayStrip(6, 7, FinishKind.FromSettings, s.LaneSpec, n));

            //Diamond: four one-way diagonal ramps (the left turns cross at the ramp terminals). Node tangents
            //are shared with the roads they attach to, so low spline weights keep every ramp hugging its own
            //chord instead of sweeping along those roads and crossing the other ramps.
            if (!cloverleaf) {
                strips.Add(Ramp(1, 5));
                strips.Add(Ramp(5, 2));
                strips.Add(Ramp(2, 6));
                strips.Add(Ramp(6, 1));
            } else {
                //Cloverleaf: left turns get 270 degree loop ramps circling the quadrant corners,
                //right turns get gentle outer quarter ramps; the straight diagonals would duplicate the loops.
                OuterRamp(2, 5, u, -v);
                OuterRamp(5, 1, -v, -u);
                OuterRamp(1, 6, -u, v);
                OuterRamp(6, 2, v, u);
                AddLoop(2, 6, u, v);
                AddLoop(1, 5, -u, -v);
                AddLoop(6, 1, v, -u);
                AddLoop(5, 2, -v, u);
            }

            return new JunctionPlan(nodes, strips, [], null, center);

            PlannedStrip Ramp(int aIdx, int bIdx) {
                var laneStrips = new List<PlannedLaneStrip>(n);
                for (int k = 0; k < n; k++) laneStrips.Add(new(aIdx, k, bIdx, k, true, s.LaneSpec, 0));
                return new(aIdx, bIdx, laneStrips, FinishKind.FromSettings, null, null, null, 0.15f, 0.15f);
            }

            void OuterRamp(int aIdx, int bIdx, Vector3 a, Vector3 b) {
                var A = nodes[aIdx];
                var B = nodes[bIdx];
                float yMid = (A.Y + B.Y) / 2;
                var chord = Vector3.Normalize(b - a);
                int midIdx = nodes.Count;
                nodes.Add(new(Offset(center, a + b, 0.8f * l, yMid), chord, CloneLanes(armLanes), yMid));

                var lanesOut = new List<PlannedLaneStrip>(n);
                var lanesIn = new List<PlannedLaneStrip>(n);
                for (int k = 0; k < n; k++) {
                    lanesOut.Add(new(aIdx, k, midIdx, k, true, s.LaneSpec, 0));
                    lanesIn.Add(new(midIdx, k, bIdx, k, true, s.LaneSpec, 0));
                }
                strips.Add(new(aIdx, midIdx, lanesOut, FinishKind.FromSettings, null, null, null, 0.25f, 1f));
                strips.Add(new(midIdx, bIdx, lanesIn, FinishKind.FromSettings, null, null, null, 1f, 0.25f));
            }

            void AddLoop(int aIdx, int bIdx, Vector3 a, Vector3 b) {
                float rLoop = l;
                var A = nodes[aIdx];
                var B = nodes[bIdx];
                var corner = Offset(center, a + b, rLoop, 0);
                var yMidA = A.Y + (B.Y - A.Y) / 3f;
                var yMidB = A.Y + (B.Y - A.Y) * 2f / 3f;
                int midAIdx = nodes.Count;
                nodes.Add(new(Offset(corner, a, rLoop, yMidA), b, CloneLanes(armLanes), yMidA));
                int midBIdx = nodes.Count;
                nodes.Add(new(Offset(corner, b, rLoop, yMidB), -a, CloneLanes(armLanes), yMidB));

                var lanesAB = new List<PlannedLaneStrip>(n);
                var lanesMM = new List<PlannedLaneStrip>(n);
                var lanesBB = new List<PlannedLaneStrip>(n);
                for (int k = 0; k < n; k++) {
                    lanesAB.Add(new(aIdx, k, midAIdx, k, true, s.LaneSpec, 0));
                    lanesMM.Add(new(midAIdx, k, midBIdx, k, true, s.LaneSpec, 0));
                    lanesBB.Add(new(midBIdx, k, bIdx, k, true, s.LaneSpec, 0));
                }
                strips.Add(new(aIdx, midAIdx, lanesAB, FinishKind.Deck, null, null, null, 0.15f, 1f));
                strips.Add(new(midAIdx, midBIdx, lanesMM, FinishKind.Deck));
                strips.Add(new(midBIdx, bIdx, lanesBB, FinishKind.Deck, null, null, null, 1f, 0.15f));
            }
        }

        private static Vector3 Offset(Vector3 origin, Vector3 dir, float distance, float y)
            => new(origin.X + dir.X * distance, y, origin.Z + dir.Z * distance);
    }
}

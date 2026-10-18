using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Numerics;
using TranSimCS.Geometry;
using TranSimCS.Roads;
using TranSimCS.Roads.Node;
using TranSimCS.Roads.Section;
using TranSimCS.Roads.Strip;
using TranSimCS.SilkNet;
using TranSimCS.TrafficLights;
using TranSimCS.Worlds;

namespace TranSimCS.Mode.JunctionGenerator {
    public static class JunctionBuilder {
        /// <summary>Resolves a planned finish kind into a concrete finish, clamping depth so roads lying below are never covered.</summary>
        public static RoadFinish ResolveFinish(TSWorld world, FinishKind kind, RoadFinish userFinish, Vector3 center, float surfaceY, float elevation) {
            RoadFinish desired = kind switch {
                FinishKind.Kerb => new RoadFinish(Surface.Concrete, 0.2f, 1.0f),
                FinishKind.ElevatedWall => new RoadFinish(Surface.Concrete, 0.1f, MathF.Max(0.5f, elevation + 0.3f)),
                FinishKind.Deck => new RoadFinish(Surface.Concrete, 0.15f, 0.8f),
                _ => userFinish
            };
            float? obstacleY = HighestRoadBelow(world, center, surfaceY);
            if (obstacleY != null) {
                float clearance = surfaceY - obstacleY.Value - 0.5f;
                if (clearance < 0.4f)
                    return new RoadFinish(Surface.None, 0, 0.1f);
                if (desired.depth > clearance)
                    return new RoadFinish(desired.subsurface, desired.angle, clearance);
            }
            return desired;
        }

        private static float? HighestRoadBelow(TSWorld world, Vector3 center, float surfaceY) {
            float? best = null;
            foreach (var node in world.Nodes.data) {
                var nodeY = node.CenterPosition.Y;
                if (nodeY >= surfaceY - 0.3f) continue;
                var halfExtent = MathF.Max(MathF.Abs(node.Bounds.Min), MathF.Abs(node.Bounds.Max)) + 3f;
                var dx = node.CenterPosition.X - center.X;
                var dz = node.CenterPosition.Z - center.Z;
                if (MathF.Sqrt(dx * dx + dz * dz) <= halfExtent) {
                    if (best == null || nodeY > best.Value) best = nodeY;
                }
            }
            return best;
        }

        public static void Build(GameWindow menu, JunctionPlan plan) {
            var world = menu.World;
            if (world == null) return;

            //Pass 1: create the road nodes
            var nodes = new RoadNode[plan.Nodes.Count];
            for (int i = 0; i < plan.Nodes.Count; i++) {
                var pn = plan.Nodes[i];
                var pos = pn.Position;
                var tangent = pn.Tangent;
                var node = new RoadNode("", new PositionEulerAngles(pos,
                    GeometryUtils.RadiansToField(MathF.Atan2(tangent.X, tangent.Z)),
                    MathF.Atan2(tangent.Y, GeometryUtils.hypot2(tangent.X, tangent.Z)),
                    0f));
                foreach (var lane in pn.Lanes) node.AddLane(lane);
                world.Nodes.data.Add(node);
                nodes[i] = node;
            }

            //Pass 2: create the road strips
            var created = new HashSet<RoadNode>(nodes);
            foreach (var strip in plan.Strips) {
                var nodeA = nodes[strip.NodeA];
                var nodeB = nodes[strip.NodeB];
                var halfA = ResolveHalf(nodeA, nodeB.CenterPosition, strip.ForcedEndA);
                var halfB = ResolveHalf(nodeB, nodeA.CenterPosition, strip.ForcedEndB);

                //A stub end connects to an existing road node end nearby when there is one
                if (strip.StubNode is int stubIdx) {
                    var armPos = (stubIdx == strip.NodeA ? nodeB : nodeA).CenterPosition;
                    if (FindNodeEndNear(world, nodes[stubIdx].CenterPosition, armPos, created) is { } attach) {
                        var armNode = stubIdx == strip.NodeA ? nodeB : nodeA;
                        var armHalf = stubIdx == strip.NodeA ? halfB : halfA;
                        var road = world.GetOrMakeRoadStrip(attach, armHalf);
                        var armY = plan.Nodes[stubIdx == strip.NodeA ? strip.NodeB : strip.NodeA].Y;
                        var surfaceY = MathF.Max(armY, attach.RoadNode.CenterPosition.Y);
                        road.Finish = ResolveFinish(world, strip.Finish, menu.RoadFinish,
                            (attach.RoadNode.CenterPosition + armHalf.RoadNode.CenterPosition) / 2, surfaceY, MathF.Max(0f, surfaceY));
                        AddLaneStrips(road, attach.RoadNode, attach.End, armHalf.RoadNode, armHalf.End, strip);
                        world.Nodes.data.Remove(nodes[stubIdx]);
                        continue;
                    }
                }

                var surface = MathF.Max(plan.Nodes[strip.NodeA].Y, plan.Nodes[strip.NodeB].Y);
                var normalRoad = world.GetOrMakeRoadStrip(halfA, halfB);
                if (strip.StartWeight != 1f) normalRoad.SplineWeightStart = strip.StartWeight;
                if (strip.EndWeight != 1f) normalRoad.SplineWeightEnd = strip.EndWeight;
                normalRoad.Finish = ResolveFinish(world, strip.Finish, menu.RoadFinish,
                    (nodeA.CenterPosition + nodeB.CenterPosition) / 2, surface, MathF.Max(0f, surface));
                AddLaneStrips(normalRoad, nodeA, halfA.End, nodeB, halfB.End, strip);
            }

            //Pass 3: create the road sections
            var builtSections = new List<RoadSection>();
            foreach (var section in plan.Sections) {
                var roadSection = new RoadSection();
                for (int i = 0; i < section.Nodes.Length; i++) {
                    var half = ResolveHalf(nodes[section.Nodes[i]], plan.Center, section.Ends?[i]);
                    half.ConnectedSection.Value = roadSection;
                }
                world.RoadSections.data.Add(roadSection);
                roadSection.Finish = ResolveFinish(world, section.Finish, menu.RoadFinish, plan.Center, 0, 0);
                builtSections.Add(roadSection);
            }

            //Pass 4: create the traffic light group and phases
            if (plan.Lights is { } lights) {
                var group = new TrafficLightGroup();
                world.TrafficLights.data.Add(group);
                foreach (var sectionIdx in lights.SectionIndex)
                    builtSections[sectionIdx].TrafficLightGroup = group;
                foreach (var phaseArmNodes in lights.PhaseArmNodeGroups) {
                    var green = new HashSet<HalfLane>();
                    foreach (var armIdx in phaseArmNodes) {
                        var armNode = nodes[armIdx];
                        var junctionFacing = FacingHalf(armNode, plan.Center).End;
                        var arrivalEnd = junctionFacing.Negate();
                        for (int k = 0; k < armNode.SortedLanes.Count; k++) {
                            var hl = armNode.SortedLanes[k].GetHalfLane(arrivalEnd);
                            if (hl.HasIncomingLaneStrip) {
                                green.Add(hl);
                                hl.HasTrafficLight = true;
                            }
                        }
                    }
                    group.Phases.Add(new TrafficLightPhase(lights.Duration, ImmutableHashSet.CreateRange(green)));
                }
                group.PhaseId = 0;
                group.Time = 0;
            }
        }

        /// <summary>The half of <paramref name="node"/> whose forward direction points at <paramref name="otherPos"/>.</summary>
        private static HalfNode FacingHalf(RoadNode node, Vector3 otherPos) {
            var toOther = otherPos - node.CenterPosition;
            if (Vector3.Dot(node.Cache.ReferenceFrame.Z, toOther) > 0) return node.FrontHalf;
            return node.RearHalf;
        }

        private static HalfNode ResolveHalf(RoadNode node, Vector3 otherPos, NodeEnd? forced)
            => forced == NodeEnd.Forward ? node.FrontHalf
             : forced == NodeEnd.Backward ? node.RearHalf
             : FacingHalf(node, otherPos);

        private const float AttachDistance = 20f;
        private const float AttachMaxHeightDifference = 3f;

        /// <summary>The half-node of the nearest existing road node within attach distance of <paramref name="stubPos"/>, facing <paramref name="armPos"/>.</summary>
        private static HalfNode? FindNodeEndNear(TSWorld world, Vector3 stubPos, Vector3 armPos, HashSet<RoadNode> exclude) {
            HalfNode? best = null;
            var bestDist = AttachDistance;
            foreach (var node in world.Nodes.data) {
                if (exclude.Contains(node)) continue;
                var dx = node.CenterPosition.X - stubPos.X;
                var dz = node.CenterPosition.Z - stubPos.Z;
                var dist = MathF.Sqrt(dx * dx + dz * dz);
                if (dist >= bestDist) continue;
                if (MathF.Abs(node.CenterPosition.Y - stubPos.Y) >= AttachMaxHeightDifference) continue;
                bestDist = dist;
                best = ResolveHalf(node, armPos, null);
            }
            return best;
        }

        private static void AddLaneStrips(RoadStrip road, RoadNode nodeA, NodeEnd endA, RoadNode nodeB, NodeEnd endB, PlannedStrip strip) {
            foreach (var ls in strip.LaneStrips) {
                if (ls.LaneA >= nodeA.SortedLanes.Count || ls.LaneB >= nodeB.SortedLanes.Count) continue;
                var a = nodeA.SortedLanes[ls.LaneA].GetHalfLane(endA);
                var b = nodeB.SortedLanes[ls.LaneB].GetHalfLane(endB);
                var spec = ls.Spec;
                if (ls.ExtraFlags != 0) spec.Flags |= ls.ExtraFlags;
                LaneStrip laneStrip;
                if (ls.OneWayAToB || a.MiddlePosition >= 0) {
                    laneStrip = new LaneStrip(a, b, spec);
                } else {
                    //Directed B→A relative to the planned pair ordering; flip merge flags like LaneReconcillation does
                    spec.Flags = spec.Flags.LongitudinalReverse();
                    laneStrip = new LaneStrip(b, a, spec);
                }
                road.AddLaneStrip(laneStrip);
            }
        }
    }
}

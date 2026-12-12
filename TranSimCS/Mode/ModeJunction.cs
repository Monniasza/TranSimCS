using System;
using System.Numerics;
using ImGuiNET;
using Silk.NET.Input;
using TranSimCS.Geometry;
using TranSimCS.Mode.JunctionGenerator;
using TranSimCS.Model;
using TranSimCS.Roads.Node;
using TranSimCS.Select;
using TranSimCS.Setting;
using TranSimCS.SilkNet;
using TranSimCS.Spline;
using TranSimCS.Worlds;

namespace TranSimCS.Mode {
    public class ModeJunction : IMode {
        public readonly GameWindow Menu;

        private JunctionSettings settings = new();
        private JunctionPlan? preview;
        private Vector3? center;
        private float centerPlacementY;
        private string status = "";

        public ModeJunction(GameWindow menu) {
            Menu = menu;
        }

        public char Icon() => FontIcons.Plus;
        public string Title() => "Junction generator";

        void IMode.DrawUI() {
            if (ImGui.Begin("Junction generator")) {
                string[] typeNames = ["Intersection", "Roundabout", "Diamond", "Cloverleaf"];
                for (int i = 0; i < typeNames.Length; i++) {
                    if (i != 0) ImGui.SameLine();
                    bool isActive = (int)settings.Type == i;
                    if (ImGui.Checkbox(typeNames[i], ref isActive)) settings.Type = (JunctionType)i;
                }
                if (settings.Type is JunctionType.Intersection or JunctionType.Roundabout)
                    ImGui.SliderInt("Arms", ref settings.Arms, 3, 6);
                if (settings.Type == JunctionType.Roundabout)
                    ImGui.SliderInt("Ring lanes", ref settings.CirculationLanes, 1, 3);
                ImGui.DragFloat("Radius [m]", ref settings.Radius, 0.1f, 5f, 500f);
                ImGui.DragFloat("Rotation [deg]", ref settings.RotationDeg, 1f, -180f, 180f);
                ImGui.DragFloat("Stub length [m]", ref settings.StubLength, 0.5f, 5f, 500f);
                ImGui.SliderInt("Arm lanes on the left", ref settings.LeftLanes, 1, 4);
                ImGui.SliderInt("Arm lanes on the right", ref settings.RightLanes, 1, 4);
                ImGui.DragFloat("Arm median [m]", ref settings.MedianWidth, 0.1f, 0f, 20f);
                if (settings.Type is JunctionType.DiamondInterchange or JunctionType.CloverleafInterchange)
                    ImGui.DragFloat("Upper level [m]", ref settings.UpperElevation, 0.5f, 6f, 100f);

                string[] lightModes = ["Auto", "Always", "Never"];
                int lightMode = (int)settings.Lights;
                if (ImGui.Combo("Traffic lights", ref lightMode, lightModes, lightModes.Length))
                    settings.Lights = (JunctionLightMode)lightMode;
                ImGui.DragFloat("Phase duration [s]", ref settings.PhaseDuration, 0.5f, 1f, 120f);

                Menu.ShowNodeCreator();
                Menu.ShowLaneCreator();
                Menu.ShowFinishSettings();
                Menu.ShowSnappingSettings();

                if (center == null)
                    ImGui.Text("[LMB] place junction center on the ground (hover a road end to snap)");
                else
                    ImGui.Text("[LMB] build, [RMB] cancel");
                ImGui.Text(status);
                ImGui.End();
            }
        }

        void IMode.Update(double dt) {
            settings.LaneSpec = Menu.LaneSpec;
            var mousePos = GeometryUtils.IntersectRayPlane(Menu.MouseRay, Menu.snappingGrid.CreateSnappingPlane());
            if (Menu.SnappingEnabled) mousePos = Menu.snappingGrid.Snap(mousePos);
            status = $"{settings.LeftLanes}+{settings.RightLanes} lanes";
            if (!mousePos.IsFinite()) {
                preview = null;
                return;
            }
            if (center == null) {
                preview = null;
                return;
            }
            var center3D = new Vector3(mousePos.X, centerPlacementY, mousePos.Z);
            preview = JunctionPlanner.Plan(settings, center3D);
            if (preview == null) status += " (invalid)";
        }

        void IMode.OnMousePress(MouseButton button) {
            if (button == MouseButton.Right) {
                center = null;
                preview = null;
                return;
            }
            if (button != MouseButton.Left) return;
            if (center == null) {
                //Place the center: snap to a road node end, or use the mouse ray on the snapping plane
                var nodeEnd = Menu.MouseOver?.AsRoadElement()?.GetNodeEnd();
                if (nodeEnd != null) {
                    center = nodeEnd.CenterPosition;
                    centerPlacementY = nodeEnd.CenterPosition.Y;
                } else {
                    var mousePos = GeometryUtils.IntersectRayPlane(Menu.MouseRay, Menu.snappingGrid.CreateSnappingPlane());
                    if (Menu.SnappingEnabled) mousePos = Menu.snappingGrid.Snap(mousePos);
                    center = new Vector3(mousePos.X, 0, mousePos.Z);
                    centerPlacementY = mousePos.Y;
                }
            } else if (preview != null) {
                JunctionBuilder.Build(Menu.World, Menu.RoadFinish, preview);
                center = null;
                preview = null;
            }
        }

        void IMode.OnKeyPress(Key key) {
            switch (key) {
                case Key.PageUp:
                    settings.UpperElevation += 1;
                    break;
                case Key.PageDown:
                    settings.UpperElevation = MathF.Max(0, settings.UpperElevation - 1);
                    break;
                case Key.R:
                    settings.RotationDeg = WrapDeg(settings.RotationDeg + (ImGui.IsKeyDown(ImGuiKey.ModShift) ? -15 : 15));
                    break;
            }
        }

        void IMode.Draw3D(RenderTarget target, MultiMesh renderMeshPool) {
            if (preview == null) {
                //Hover highlight on an attachable node end
                var nodeEnd = Menu.MouseOver?.AsRoadElement()?.GetNodeEnd();
                if (nodeEnd != null) {
                    var bin = renderMeshPool.GetOrCreateRenderBinForced(Materials.WhiteTransparent);
                    var c = nodeEnd.CenterPosition;
                    const int segments = 24;
                    const float radius = 1.5f;
                    for (int i = 0; i < segments; i++) {
                        float a0 = i * MathF.Tau / segments;
                        float a1 = (i + 1) * MathF.Tau / segments;
                        bin.DrawLine(
                            c + new Vector3(MathF.Cos(a0), 0, MathF.Sin(a0)) * radius,
                            c + new Vector3(MathF.Cos(a1), 0, MathF.Sin(a1)) * radius,
                            Vector3.UnitY, Colors.White, 0.2f);
                    }
                }
                return;
            }

            var material = Materials.Asphalt;
            material.BlendMode = ModelOld.MaterialBlendMode.Transparent;
            var accuracy = Settings.RoadAccuracy;

            //Strip previews
            var asphaltBin = renderMeshPool.GetOrCreateRenderBinForced(material);
            foreach (var strip in preview.Strips) {
                var nodeA = preview.Nodes[strip.NodeA];
                var nodeB = preview.Nodes[strip.NodeB];
                if (Vector3.DistanceSquared(nodeA.Position, nodeB.Position) < 0.01f) continue;

                var endA = ResolvePreviewEnd(nodeA, nodeB.Position, strip.ForcedEndA);
                var endB = ResolvePreviewEnd(nodeB, nodeA.Position, strip.ForcedEndB);
                var tangentA = endA == NodeEnd.Forward ? nodeA.Tangent : -nodeA.Tangent;
                var tangentB = endB == NodeEnd.Forward ? nodeB.Tangent : -nodeB.Tangent;
                var lateralA = new Vector3(tangentA.Z, 0, -tangentA.X).Normalized();
                var lateralB = new Vector3(tangentB.Z, 0, -tangentB.X).Normalized();
                var widthA = nodeA.Width / 2;
                var widthB = nodeB.Width / 2;

                var leftPts = GeometryUtils.GenerateSplinePoints(
                    BuildPreviewSpline(nodeA.Position + lateralA * widthA, nodeB.Position + lateralB * widthB, tangentA, tangentB, strip.StartWeight, strip.EndWeight),
                    accuracy);
                var rightPts = GeometryUtils.GenerateSplinePoints(
                    BuildPreviewSpline(nodeA.Position - lateralA * widthA, nodeB.Position - lateralB * widthB, tangentA, tangentB, strip.StartWeight, strip.EndWeight),
                    accuracy);
                var pair = UniformTexturing.UniformTexturedTwin(leftPts, rightPts, UniformTexturing.GenerateLaneStripVertexGen(new Color(64, 64, 64, 128)));
                asphaltBin.DrawStrip(pair);
            }

            //Roundabout ring guide
            if (settings.Type == JunctionType.Roundabout) {
                var guideBin = renderMeshPool.GetOrCreateRenderBinForced(Materials.WhiteTransparent);
                const int segments = 64;
                for (int i = 0; i < segments; i++) {
                    float a0 = i * MathF.Tau / segments;
                    float a1 = (i + 1) * MathF.Tau / segments;
                    guideBin.DrawLine(
                        preview.Center + new Vector3(MathF.Sin(a0), 0, MathF.Cos(a0)) * settings.Radius,
                        preview.Center + new Vector3(MathF.Sin(a1), 0, MathF.Cos(a1)) * settings.Radius,
                        Vector3.UnitY, Colors.White, 0.15f);
                }
            }

            //Section outlines
            var sectionBin = renderMeshPool.GetOrCreateRenderBinForced(Materials.WhiteTransparent);
            foreach (var section in preview.Sections) {
                for (int i = 0; i < section.Nodes.Length; i++) {
                    var nodeA = preview.Nodes[section.Nodes[i]];
                    var nodeB = preview.Nodes[section.Nodes[(i + 1) % section.Nodes.Length]];
                    sectionBin.DrawLine(
                        nodeA.Position + nodeA.Lateral * (nodeA.Width / 2),
                        nodeB.Position + nodeB.Lateral * (nodeB.Width / 2),
                        Vector3.UnitY, Colors.Yellow, 0.2f);
                }
            }

            //Node markers
            var nodeBin = renderMeshPool.GetOrCreateRenderBinForced(Materials.Road);
            foreach (var node in preview.Nodes) {
                nodeBin.DrawLine(node.Position, node.Position + node.Tangent * 2, Vector3.UnitY, Colors.Red, 0.2f);
            }

            //Traffic light previews
            if (preview.Lights != null) {
                var lightBin = renderMeshPool.GetOrCreateRenderBinForced(Materials.White);
                foreach (var armIdx in preview.ArmNodes) {
                    var node = preview.Nodes[armIdx];
                    var pos = node.Position + node.Tangent * 2;
                    lightBin.DrawLine(pos, pos + Vector3.UnitY * 3.5f, Vector3.UnitY, Colors.Green, 0.3f);
                }
            }
        }

        void IMode.WorldChanged(TSWorld world) {
            center = null;
            preview = null;
        }

        CursorType IMode.GetCursor() => center != null ? CursorType.Add : CursorType.Default;

        private static NodeEnd ResolvePreviewEnd(PlannedNode node, Vector3 otherPos, NodeEnd? forced) {
            if (forced != null) return forced.Value;
            var toOther = otherPos - node.Position;
            return Vector3.Dot(node.Tangent, toOther) > 0 ? NodeEnd.Forward : NodeEnd.Backward;
        }

        private static Bezier3 BuildPreviewSpline(Vector3 startPos, Vector3 endPos, Vector3 startTangent, Vector3 endTangent, float startWeight, float endWeight) {
            var spline = GeometryUtils.GenerateJoinSpline(startPos, endPos, startTangent, endTangent);
            if (startWeight != 1f) spline.b = spline.a + (spline.b - spline.a) * startWeight;
            if (endWeight != 1f) spline.c = spline.d + (spline.c - spline.d) * endWeight;
            return spline;
        }

        private static float WrapDeg(float v) {
            v = (v + 180f) % 360f;
            if (v < 0) v += 360f;
            return v - 180f;
        }
    }
}

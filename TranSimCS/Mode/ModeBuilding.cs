using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ImGuiNET;
using Silk.NET.Input;
using TranSimCS.Facilities;
using TranSimCS.Geometry;
using TranSimCS.Model;
using TranSimCS.Property;
using TranSimCS.SilkNet;
using TranSimCS.Worlds;
using TranSimCS.Worlds.Building;

namespace TranSimCS.Mode {
    /// <summary>
    /// Interactive tool mode for constructing, inspecting, and managing modular facilities.
    /// Supports storage modules, terminals, socket & grid snapping, and facility network management.
    /// </summary>
    public sealed class ModeBuilding : IMode {
        public GameWindow Window { get; }

        public FacilityModuleType SelectedModuleType { get; set; } = FacilityModuleType.Hub;
        public Vector3i SelectedModuleSize = new Vector3i(8, 4, 8);
        public FacilityResourceType SelectedResource { get; set; } = FacilityResourceType.GeneralCargo;
        public float PlacementRotationDeg { get; set; } = 0f;

        public bool EnableSocketSnap { get; set; } = true;
        public float SocketSnapThreshold { get; set; } = 8.0f;

        public FacilityModule? PreviewModule { get; private set; }
        public FacilityModule? SelectedWorldModule { get; private set; }
        public SnapResult LastSnapResult { get; private set; }

        private bool _isPlacing = true;
        private string[] _moduleTypeNames = Enum.GetNames<FacilityModuleType>();
        private string[] _resourceTypeNames = Enum.GetNames<FacilityResourceType>();

        public ModeBuilding(GameWindow window) {
            Window = window ?? throw new ArgumentNullException(nameof(window));
            RecreatePreviewModule();
        }

        public char Icon() => FontIcons.Home;
        public string Title() => "Facility Builder";

        public void OnOpen() {
            RecreatePreviewModule();
            SelectedWorldModule = null;
        }

        public void OnClose() {
            PreviewModule = null;
        }

        public void WorldChanged(TSWorld world) {
            SelectedWorldModule = null;
            RecreatePreviewModule();
        }

        private void RecreatePreviewModule() {
            PreviewModule = new FacilityModule(SelectedModuleType, SelectedModuleSize);
            if (PreviewModule.Storage != null) {
                PreviewModule.Storage.PrimaryResource = SelectedResource;
            }
        }

        public void Update(double dt) {
            if (PreviewModule == null) RecreatePreviewModule();

            // Intersect mouse ray with snapping grid plane
            var plane = Window.snappingGrid.CreateSnappingPlane();
            var groundPoint = GeometryUtils.IntersectRayPlane(Window.MouseRay, plane);
            if (!groundPoint.IsFinite()) return;

            // Calculate raw candidate position and rotation
            int azimuthField = GeometryUtils.RadiansToField(PlacementRotationDeg * MathF.PI / 180f);
            PositionEulerAngles rawPos = new PositionEulerAngles(groundPoint, azimuthField);

            // Compute best snap result (Sockets & Grid)
            LastSnapResult = FacilitySnapping.FindBestSnap(
                Window.World,
                PreviewModule!,
                rawPos,
                Window.snappingGrid,
                SocketSnapThreshold,
                EnableSocketSnap,
                Window.SnappingEnabled
            );

            // Position preview module at target location
            PreviewModule!.PositionProp.Value = LastSnapResult.TargetPosition;
        }

        public void OnKeyPress(Key key) {
            if (key == Key.R) {
                PlacementRotationDeg = (PlacementRotationDeg + 90f) % 360f;
            }
            if (key == Key.Delete && SelectedWorldModule != null) {
                SelectedWorldModule.Demolish();
                SelectedWorldModule = null;
            }
        }

        public void OnMousePress(MouseButton button) {
            // Ignore mouse clicks if interacting with ImGui UI
            if (ImGui.GetIO().WantCaptureMouse) return;

            if (button == MouseButton.Left) {
                if (_isPlacing && PreviewModule != null) {
                    // Create permanent module in the game world
                    var newModule = new FacilityModule(SelectedModuleType, SelectedModuleSize);
                    newModule.PositionProp.Value = LastSnapResult.TargetPosition;
                    
                    if (newModule.Storage != null) {
                        newModule.Storage.PrimaryResource = SelectedResource;
                    }

                    // Link socket connection & facility compound if snapped
                    if (LastSnapResult.IsSnapped && LastSnapResult.SnapType == "Socket" && LastSnapResult.SnappedToModule != null) {
                        var existing = LastSnapResult.SnappedToModule;
                        newModule.FacilityId = existing.FacilityId;

                        if (LastSnapResult.CandidateSocket != null && LastSnapResult.TargetSocket != null) {
                            var placedSocket = newModule.Sockets.FirstOrDefault(s => s.SocketId == LastSnapResult.CandidateSocket.SocketId);
                            if (placedSocket != null) {
                                placedSocket.ConnectedModuleId = existing.Guid;
                                placedSocket.ConnectedSocketId = LastSnapResult.TargetSocket.SocketId;

                                LastSnapResult.TargetSocket.ConnectedModuleId = newModule.Guid;
                                LastSnapResult.TargetSocket.ConnectedSocketId = placedSocket.SocketId;
                            }
                        }

                        newModule.ConnectedModuleIds.Add(existing.Guid);
                        existing.ConnectedModuleIds.Add(newModule.Guid);
                    }

                    Window.World.Buildings.data.Add(newModule);
                    SelectedWorldModule = newModule;
                } else {
                    // Inspect hovered object
                    if (Window.MouseOver?.SelectedObj is FacilityModule fm) {
                        SelectedWorldModule = fm;
                    } else if (Window.MouseOver?.SelectedObj is BuildingUnit bu) {
                        // Check if building is in world
                        SelectedWorldModule = Window.World.Buildings.data.OfType<FacilityModule>().FirstOrDefault(m => m.Guid == bu.Guid);
                    }
                }
            } else if (button == MouseButton.Right) {
                // Toggle between placing and inspecting, or rotate
                PlacementRotationDeg = (PlacementRotationDeg + 90f) % 360f;
            }
        }

        public void Draw3D(RenderTarget target, MultiMesh renderMeshPool) {
            // 1. Draw placement ghost preview
            if (_isPlacing && PreviewModule != null) {
                var previewBin = renderMeshPool.GetOrCreateRenderBinForced(
                    LastSnapResult.IsSnapped ? Materials.Add : Materials.WhiteTransparent
                );
                
                // Temporary render preview geometry into multiMesh
                PreviewModule.GenerateGeometry(target);
            }

            // 2. Draw 3D socket indicators on existing facility modules
            var lineBin = renderMeshPool.GetOrCreateRenderBinForced(Materials.EmissiveWhite);

            foreach (var building in Window.World.Buildings.data) {
                if (building is FacilityModule module) {
                    var modPos = module.PositionProp.Value;

                    // Draw sockets
                    foreach (var socket in module.Sockets) {
                        var (wPos, wNorm) = socket.GetWorldSocket(modPos);
                        
                        // Draw small socket indicator ray/cross
                        Vector3 endPos = wPos + wNorm * 0.8f;
                        Vector3 crossX = Vector3.Normalize(Vector3.Cross(wNorm, Vector3.UnitY)) * 0.3f;
                        if (crossX.LengthSquared() < 0.01f) crossX = Vector3.UnitX * 0.3f;

                        lineBin.DrawLine(wPos, endPos, Vector3.UnitY, Colors.White, 0.2f);
                        lineBin.DrawLine(wPos - crossX, wPos + crossX, Vector3.UnitY, Colors.White, 0.2f);
                    }

                    // Draw graph connections between attached modules
                    foreach (var cId in module.ConnectedModuleIds) {
                        var neighbor = Window.World.Buildings.data.OfType<FacilityModule>().FirstOrDefault(m => m.Guid == cId);
                        if (neighbor != null && module.Guid.CompareTo(neighbor.Guid) < 0) {
                            lineBin.DrawLine(modPos.Position + Vector3.UnitY * 0.5f, neighbor.PositionProp.Value.Position + Vector3.UnitY * 0.5f, Vector3.UnitY, Colors.White, 0.3f);
                        }
                    }
                }
            }

            // 3. Highlight selected module in 3D
            if (SelectedWorldModule != null) {
                var selPos = SelectedWorldModule.PositionProp.Value.Position;
                lineBin.DrawLine(selPos, selPos + Vector3.UnitY * 6f, Vector3.UnitX, Colors.White, 0.4f);
            }
        }

        public void DrawUI() {
            if (ImGui.Begin("Modular Facility Builder")) {

                if (ImGui.BeginTabBar("FacilityTabs")) {
                    
                    // TAB 1: BUILD & PALETTE
                    if (ImGui.BeginTabItem("Build Palette")) {
                        _isPlacing = true;
                        ImGui.Text("Select Module Type to Construct:");
                        
                        int currentTypeIdx = (int)SelectedModuleType;
                        if (ImGui.Combo("Module Type", ref currentTypeIdx, _moduleTypeNames, _moduleTypeNames.Length)) {
                            SelectedModuleType = (FacilityModuleType)currentTypeIdx;
                            RecreatePreviewModule();
                        }

                        int currentResIdx = (int)SelectedResource;
                        if (ImGui.Combo("Storage Resource", ref currentResIdx, _resourceTypeNames, _resourceTypeNames.Length)) {
                            SelectedResource = (FacilityResourceType)currentResIdx;
                            RecreatePreviewModule();
                        }

                        ImGui.SeparatorText("Size");
                        bool sizeChanged = ImGui.DragInt3("Module Size (X, Y, Z)", ref SelectedModuleSize.x, 0.05f, 1, 64);
                        if (sizeChanged) RecreatePreviewModule();

                        ImGui.Separator();
                        ImGui.Text("Facility Attachment Snapping:");
                        
                        bool socketSnap = EnableSocketSnap;
                        if (ImGui.Checkbox("Enable Socket Snapping", ref socketSnap)) EnableSocketSnap = socketSnap;

                        float threshold = SocketSnapThreshold;
                        if (ImGui.SliderFloat("Socket Threshold (m)", ref threshold, 2f, 20f)) SocketSnapThreshold = threshold;

                        ImGui.Separator();
                        // Render standard Snapping Grid Controls
                        Window.ShowSnappingSettings();

                        ImGui.Separator();
                        float rot = PlacementRotationDeg;
                        if (ImGui.SliderFloat("Rotation (deg)", ref rot, 0f, 360f)) PlacementRotationDeg = rot;

                        if (ImGui.Button("Rotate +90° [R]")) PlacementRotationDeg = (PlacementRotationDeg + 90f) % 360f;
                        ImGui.SameLine();
                        if (ImGui.Button("Reset Rotation")) PlacementRotationDeg = 0f;

                        ImGui.Separator();
                        ImGui.Text($"Snap State: {LastSnapResult.SnapType}");
                        if (LastSnapResult.IsSnapped && LastSnapResult.SnappedToModule != null) {
                            ImGui.TextColored(new Vector4(0, 1, 0, 1), $"Snapped to Module: {LastSnapResult.SnappedToModule.ModuleType}");
                        }

                        ImGui.TextColored(new Vector4(0.8f, 0.8f, 0.8f, 1), "Controls: [LMB] Place Module | [RMB] Rotate | [R] Rotate | [Del] Delete Selected");

                        ImGui.EndTabItem();
                    }

                    // TAB 2: MODULE INSPECTOR
                    if (ImGui.BeginTabItem("Inspector")) {
                        _isPlacing = false;

                        if (SelectedWorldModule == null) {
                            ImGui.TextColored(new Vector4(1, 0.5f, 0, 1), "Click on a facility module in 3D to inspect it.");
                        } else {
                            var mod = SelectedWorldModule;
                            ImGui.Text($"Module Type: {mod.ModuleType}");
                            ImGui.Text($"Guid: {mod.Guid}");
                            ImGui.Text($"Facility Group ID: {mod.FacilityId}");
                            ImGui.Text($"Position: {mod.PositionProp.Value.Position}");
                            ImGui.Text($"Size: {mod.UnitSizeProp.Value}");
                            ImGui.Text($"Connected Neighbors: {mod.ConnectedModuleIds.Count}");

                            ImGui.Separator();

                            // Storage Section
                            if (mod.Storage != null) {
                                ImGui.TextColored(new Vector4(0.2f, 0.8f, 1f, 1), "--- Storage Inventory ---");
                                ImGui.Text($"Resource Type: {mod.Storage.PrimaryResource}");
                                ImGui.Text($"Stored: {mod.Storage.CurrentAmount:F1} / {mod.Storage.Capacity:F1} units");
                                ImGui.ProgressBar(mod.Storage.FillPercentage / 100f, new Vector2(0, 0), $"{mod.Storage.FillPercentage:F1}%");

                                if (ImGui.Button("Deposit +50")) mod.Storage.Deposit(50f);
                                ImGui.SameLine();
                                if (ImGui.Button("Withdraw -25")) mod.Storage.Withdraw(25f);
                                ImGui.SameLine();
                                if (ImGui.Button("Fill Storage")) mod.Storage.Deposit(mod.Storage.Capacity);
                                ImGui.SameLine();
                                if (ImGui.Button("Clear Storage")) mod.Storage.Clear();
                            } else {
                                ImGui.TextColored(new Vector4(0.5f, 0.5f, 0.5f, 1), "No storage component attached to this module.");
                            }

                            ImGui.Separator();

                            // Terminal Section
                            if (mod.Terminal != null) {
                                ImGui.TextColored(new Vector4(1f, 0.8f, 0.2f, 1), "--- Transport Terminal ---");
                                ImGui.Text($"Dock Type: {mod.Terminal.DockType}");
                                ImGui.Text($"Occupied Docks: {mod.Terminal.OccupiedSlots} / {mod.Terminal.MaxDockingSlots}");
                                ImGui.Text($"Transfer Rate: {mod.Terminal.TransferRate:F1} units/sec");

                                if (ImGui.Button("Dock Test Truck")) {
                                    mod.Terminal.TryDockVehicle($"Truck-{Guid.NewGuid().ToString()[..4]}");
                                }
                                ImGui.SameLine();
                                if (ImGui.Button("Undock All")) {
                                    var vehicles = mod.Terminal.DockedVehicles.ToList();
                                    foreach (var v in vehicles) mod.Terminal.UndockVehicle(v);
                                }

                                if (mod.Storage != null && ImGui.Button("Simulate 5s Transfer (Unload)")) {
                                    mod.Terminal.ProcessTransfer(mod.Storage, 5.0f, false, 50f, 100f);
                                }
                            } else {
                                ImGui.TextColored(new Vector4(0.5f, 0.5f, 0.5f, 1), "No terminal component attached to this module.");
                            }

                            ImGui.Separator();

                            if (ImGui.Button("Demolish Module")) {
                                mod.Demolish();
                                SelectedWorldModule = null;
                            }
                        }

                        ImGui.EndTabItem();
                    }

                    // TAB 3: FACILITY MANAGER
                    if (ImGui.BeginTabItem("Facility Manager")) {
                        var facilities = ModularFacility.GetFacilitiesInWorld(Window.World);
                        
                        ImGui.Text($"Total Modular Facilities in World: {facilities.Count}");
                        ImGui.Text($"Total Facility Modules: {Window.World.Buildings.data.OfType<FacilityModule>().Count()}");

                        ImGui.Separator();
                        ImGui.Text("World Storage Totals:");
                        foreach (FacilityResourceType res in Enum.GetValues<FacilityResourceType>()) {
                            float cap = facilities.Sum(f => f.GetTotalStorageCapacity(res));
                            float stored = facilities.Sum(f => f.GetTotalStoredAmount(res));
                            if (cap > 0f) {
                                ImGui.Text($"  {res}: {stored:F1} / {cap:F1} units ({(stored / cap * 100f):F1}%)");
                            }
                        }

                        ImGui.Separator();
                        ImGui.Text("Facility Network Overview:");
                        foreach (var fac in facilities) {
                            if (ImGui.TreeNode($"Facility: {fac.Name} ({fac.Modules.Count} Modules)")) {
                                ImGui.Text($"Is Single Connected Graph: {(fac.IsConnectedGraph() ? "Yes" : "No (Fragmented)")}");
                                ImGui.Text($"Total Active Docks: {fac.TotalOccupiedDocks} / {fac.TotalMaxDocks}");
                                ImGui.Text($"Total Transfer Throughput: {fac.TotalTransferRate:F1} u/s");

                                if (ImGui.Button($"Fill Facility Cargo ({fac.Name})")) {
                                    fac.DepositToFacility(FacilityResourceType.GeneralCargo, 500f);
                                }

                                ImGui.TreePop();
                            }
                        }

                        ImGui.EndTabItem();
                    }

                    ImGui.EndTabBar();
                }

                ImGui.End();
            }
        }

        public HighlightColors SelectionColors() => HighlightColors.DefaultHighlightColor;
        public CursorType GetCursor() => _isPlacing ? CursorType.Open : CursorType.Default;
    }
}

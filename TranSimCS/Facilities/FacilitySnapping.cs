using System;
using System.Collections.Generic;
using System.Numerics;
using TranSimCS.Geometry;
using TranSimCS.Snapping;
using TranSimCS.Worlds;

namespace TranSimCS.Facilities {
    public struct SnapResult {
        public bool IsSnapped;
        public PositionEulerAngles TargetPosition;
        public FacilityModule? SnappedToModule;
        public FacilitySocket? TargetSocket;
        public FacilitySocket? CandidateSocket;
        public string SnapType; // "Socket", "Grid", or "None"
    }

    /// <summary>
    /// Computes snapping alignments for facility modules (Socket-to-Socket and SnappingGrid).
    /// Enforces common floor level alignment when snapping modules of varying heights.
    /// </summary>
    public static class FacilitySnapping {
        /// <summary>
        /// Finds the best snap alignment for a candidate module near a target world position.
        /// </summary>
        public static SnapResult FindBestSnap(
            TSWorld world,
            FacilityModule candidateModule,
            PositionEulerAngles candidatePos,
            SnappingGrid? grid = null,
            float socketSnapThreshold = 6.0f,
            bool allowSocketSnap = true,
            bool allowGridSnap = true) {

            SnapResult bestResult = new SnapResult {
                IsSnapped = false,
                TargetPosition = candidatePos,
                SnapType = "None"
            };

            if (candidateModule == null) return bestResult;

            // 1. Try Socket-to-Socket Snapping
            if (allowSocketSnap && world != null) {
                float minDistance = socketSnapThreshold;
                SnapResult socketSnap = default;
                bool foundSocketSnap = false;

                foreach (var building in world.Buildings.data) {
                    if (building is FacilityModule existingModule && existingModule != candidateModule) {
                        foreach (var targetSocket in existingModule.Sockets) {
                            var (targetWorldPos, targetWorldNormal) = targetSocket.GetWorldSocket(existingModule.PositionProp.Value);

                            foreach (var candSocket in candidateModule.Sockets) {
                                // Calculate distance between rough candidate socket position and target socket
                                var (candWorldPosR, _) = candSocket.GetWorldSocket(candidatePos);
                                float dist = Vector3.Distance(candWorldPosR, targetWorldPos);

                                if (dist < minDistance) {
                                    minDistance = dist;
                                    
                                    // Calculate exact aligned orientation for candidate module
                                    // Desired candidate socket normal points opposite to target socket normal
                                    var desiredNormal = -targetWorldNormal;
                                    float targetAzimuthRad = MathF.Atan2(targetWorldNormal.X, targetWorldNormal.Z);
                                    float desiredAzimuthRad = targetAzimuthRad + MathF.PI;
                                    float candLocalAzimuthRad = MathF.Atan2(candSocket.LocalNormal.X, candSocket.LocalNormal.Z);
                                    
                                    float candModuleAzimuthRad = desiredAzimuthRad - candLocalAzimuthRad;
                                    int candModuleAzimuthField = GeometryUtils.RadiansToField(candModuleAzimuthRad);

                                    // Build temporary position with calculated azimuth
                                    var alignedRotationPos = new PositionEulerAngles(
                                        Vector3.Zero,
                                        candModuleAzimuthField,
                                        candidatePos.Inclination,
                                        candidatePos.Tilt
                                    );

                                    // Transform candidate socket local position by new rotation
                                    var rotMatrix = alignedRotationPos.CalcReferenceMatrix();
                                    var candLocalOffsetWorld = Vector3.Transform(candSocket.LocalPosition, rotMatrix);
                                    
                                    // Final candidate module origin position so sockets coincide
                                    Vector3 alignedOrigin = targetWorldPos - candLocalOffsetWorld;

                                    // Enforce common floor level for side-by-side modules of different heights
                                    if (candSocket.SocketType != "Roof" && targetSocket.SocketType != "Roof") {
                                        alignedOrigin.Y = existingModule.PositionProp.Value.Position.Y;
                                    }

                                    PositionEulerAngles finalPos = new PositionEulerAngles(
                                        alignedOrigin,
                                        candModuleAzimuthField,
                                        candidatePos.Inclination,
                                        candidatePos.Tilt
                                    );

                                    socketSnap = new SnapResult {
                                        IsSnapped = true,
                                        TargetPosition = finalPos,
                                        SnappedToModule = existingModule,
                                        TargetSocket = targetSocket,
                                        CandidateSocket = candSocket,
                                        SnapType = "Socket"
                                    };
                                    foundSocketSnap = true;
                                }
                            }
                        }
                    }
                }

                if (foundSocketSnap) {
                    return socketSnap;
                }
            }

            // 2. Try Grid Snapping fallback
            if (allowGridSnap && grid != null) {
                Vector3 snappedPos = grid.Snap(candidatePos.Position);
                PositionEulerAngles gridPos = candidatePos;
                gridPos.Position = snappedPos;

                return new SnapResult {
                    IsSnapped = true,
                    TargetPosition = gridPos,
                    SnapType = "Grid"
                };
            }

            return bestResult;
        }
    }
}

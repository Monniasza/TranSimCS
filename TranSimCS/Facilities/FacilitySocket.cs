using System;
using System.Numerics;
using TranSimCS.Geometry;
using TranSimCS.Worlds;

namespace TranSimCS.Facilities {
    /// <summary>
    /// Represents an attachment socket on a facility module.
    /// Sockets allow precise module-to-module snapping and network linkage.
    /// </summary>
    public class FacilitySocket {
        public string SocketId { get; set; } = "Socket";
        public Vector3 LocalPosition { get; set; }
        public Vector3 LocalNormal { get; set; }
        public string SocketType { get; set; } = "Standard";
        
        public Guid? ConnectedModuleId { get; set; }
        public string? ConnectedSocketId { get; set; }

        public FacilitySocket() { }

        public FacilitySocket(string id, Vector3 localPos, Vector3 localNormal, string type = "Standard") {
            SocketId = id;
            LocalPosition = localPos;
            LocalNormal = Vector3.Normalize(localNormal);
            SocketType = type;
        }

        /// <summary>
        /// Calculates the world position and world facing normal of this socket given the host module's position/rotation.
        /// </summary>
        public (Vector3 WorldPosition, Vector3 WorldNormal) GetWorldSocket(PositionEulerAngles modulePos) {
            var refFrame = modulePos.CalcReferenceFrame();
            var matrix = modulePos.CalcReferenceMatrix();
            var worldPos = Vector3.Transform(LocalPosition, matrix);
            var worldNormal = Vector3.TransformNormal(LocalNormal, matrix);
            return (worldPos, Vector3.Normalize(worldNormal));
        }

        public bool IsConnected => ConnectedModuleId.HasValue;
    }
}

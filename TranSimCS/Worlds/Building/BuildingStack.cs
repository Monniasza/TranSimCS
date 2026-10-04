using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using TranSimCS.Facilities;
using TranSimCS.Geometry;
using TranSimCS.Roads;
using TranSimCS.Save2;
using TranSimCS.Worlds.Stack;

namespace TranSimCS.Worlds.Building {
    public class BuildingStack : ObjectStack<BuildingUnit, BuildingStack> {
        public readonly TrackerSpatial<BuildingUnit, BuildingStack> spatial;

        public BuildingStack(TSWorld world): base(world) {
            spatial = new(world);
            stackTrackers.Add(spatial);
        }

        public override BuildingUnit ReadElementFromJson(ref Utf8JsonReader reader, JsonSerializerOptions options) {
            PositionEulerAngles? pos = null;
            Vector3i? size = null;
            Guid? guid = null;
            
            int? moduleTypeInt = null;
            Guid? facilityId = null;
            float? storageCap = null;
            float? storageAmount = null;
            int? storageResourceInt = null;
            int? dockTypeInt = null;
            int? maxDocks = null;
            float? transferRate = null;
            List<Guid> connectedIds = new();

            var objPosConverter = new ObjPosConverter();
            var vectorConverter = new Vector3iConverter();
            JsonProcessor.ReadJsonObjectProperties(ref reader, (ref reader0, propertyName) => {
                switch (propertyName.ToLower()) {
                    case "id":
                        reader0.Read();
                        guid = Guid.Parse(reader0.GetString()!);
                        break;
                    case "pos":
                        pos = objPosConverter.Read(ref reader0, typeof(PositionEulerAngles), options);
                        break;
                    case "size":
                        size = vectorConverter.Read(ref reader0, typeof(Vector3i), options);
                        break;
                    case "moduletype":
                        reader0.Read();
                        moduleTypeInt = reader0.GetInt32();
                        break;
                    case "facilityid":
                        reader0.Read();
                        facilityId = Guid.Parse(reader0.GetString()!);
                        break;
                    case "storagecap":
                        reader0.Read();
                        storageCap = reader0.GetSingle();
                        break;
                    case "storageamount":
                        reader0.Read();
                        storageAmount = reader0.GetSingle();
                        break;
                    case "storageresource":
                        reader0.Read();
                        storageResourceInt = reader0.GetInt32();
                        break;
                    case "docktype":
                        reader0.Read();
                        dockTypeInt = reader0.GetInt32();
                        break;
                    case "maxdocks":
                        reader0.Read();
                        maxDocks = reader0.GetInt32();
                        break;
                    case "transferrate":
                        reader0.Read();
                        transferRate = reader0.GetSingle();
                        break;
                    case "connectedids":
                        JsonProcessor.ReadJsonArrayProperties(ref reader0, (ref Utf8JsonReader r, int idx) => {
                            //r.Read();
                            if (Guid.TryParse(r.GetString(), out var g)) connectedIds.Add(g);
                        });
                        break;
                }
            });

            if (guid == null) throw new JsonException("Missing id property");
            if (pos == null) throw new JsonException($"Missing pos property for building {guid}");
            if (size == null) throw new JsonException($"Missing size property for building {guid}");

            if (moduleTypeInt.HasValue) {
                var facilityModule = new FacilityModule((FacilityModuleType)moduleTypeInt.Value, size.Value);
                facilityModule.Guid = guid.Value;
                facilityModule.PositionProp.Value = pos.Value;
                if (facilityId.HasValue) facilityModule.FacilityId = facilityId.Value;
                
                if (storageCap.HasValue && facilityModule.Storage != null) {
                    facilityModule.Storage.Capacity = storageCap.Value;
                    if (storageAmount.HasValue) facilityModule.Storage.CurrentAmount = storageAmount.Value;
                    if (storageResourceInt.HasValue) facilityModule.Storage.PrimaryResource = (FacilityResourceType)storageResourceInt.Value;
                }

                if (dockTypeInt.HasValue && facilityModule.Terminal != null) {
                    facilityModule.Terminal.DockType = (TerminalDockType)dockTypeInt.Value;
                    if (maxDocks.HasValue) facilityModule.Terminal.MaxDockingSlots = maxDocks.Value;
                    if (transferRate.HasValue) facilityModule.Terminal.TransferRate = transferRate.Value;
                }

                facilityModule.ConnectedModuleIds.AddRange(connectedIds);
                return facilityModule;
            }

            BuildingUnit building = new();
            building.Guid = guid.Value;
            building.UnitSizeProp.Value = size.Value;
            building.PositionProp.Value = pos.Value;
            return building;
        }

        public override void SaveElementToJson(Utf8JsonWriter writer, BuildingUnit value, JsonSerializerOptions options) {
            writer.WriteStartObject();
            writer.WriteString("id", value.Guid.ToString());

            writer.WritePropertyName("pos");
            var objPosConverter = new ObjPosConverter();
            objPosConverter.Write(writer, value.PositionProp.Value, options);

            writer.WritePropertyName("size");
            var vecConverter = new Vector3iConverter();
            vecConverter.Write(writer, value.UnitSizeProp.Value, options);

            if (value is FacilityModule fm) {
                writer.WriteNumber("moduleType", (int)fm.ModuleType);
                writer.WriteString("facilityId", fm.FacilityId.ToString());

                if (fm.Storage != null) {
                    writer.WriteNumber("storageCap", fm.Storage.Capacity);
                    writer.WriteNumber("storageAmount", fm.Storage.CurrentAmount);
                    writer.WriteNumber("storageResource", (int)fm.Storage.PrimaryResource);
                }

                if (fm.Terminal != null) {
                    writer.WriteNumber("dockType", (int)fm.Terminal.DockType);
                    writer.WriteNumber("maxDocks", fm.Terminal.MaxDockingSlots);
                    writer.WriteNumber("transferRate", fm.Terminal.TransferRate);
                }

                if (fm.ConnectedModuleIds.Count > 0) {
                    writer.WritePropertyName("connectedIds");
                    writer.WriteStartArray();
                    foreach (var cId in fm.ConnectedModuleIds) {
                        writer.WriteStringValue(cId.ToString());
                    }
                    writer.WriteEndArray();
                }
            }

            writer.WriteEndObject();
        }
    }
}

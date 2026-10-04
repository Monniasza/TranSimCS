using System;

namespace TranSimCS.Facilities {
    /// <summary>
    /// Types of modular facility components that can be constructed.
    /// </summary>
    public enum FacilityModuleType {
        /// <summary>
        /// Central administration, power, and command hub.
        /// </summary>
        Hub,
        /// <summary>
        /// Covered warehouse for general cargo and container storage.
        /// </summary>
        StorageWarehouse,
        /// <summary>
        /// Cylindrical tank for fluid and fuel storage.
        /// </summary>
        FluidStorage,
        /// <summary>
        /// Dedicated loading docks for cargo trucks and vans.
        /// </summary>
        TruckTerminal,
        /// <summary>
        /// Rail platform interface for freight trains.
        /// </summary>
        FreightRailTerminal,
        /// <summary>
        /// Passenger station and bus transfer terminal.
        /// </summary>
        PassengerTerminal,
        /// <summary>
        /// Structural utility bridge or conveyor corridor connecting modules.
        /// </summary>
        Connector,
        /// <summary>
        /// Industrial processing or assembly unit.
        /// </summary>
        ProcessingPlant
    }

    /// <summary>
    /// Types of resources/cargo handled by facility storage units.
    /// </summary>
    public enum FacilityResourceType {
        GeneralCargo,
        Containers,
        Fluids,
        RawMaterials,
        Passengers
    }

    /// <summary>
    /// Vehicle docking interface types for terminal modules.
    /// </summary>
    public enum TerminalDockType {
        Truck,
        Rail,
        Bus,
        Maritime
    }
}

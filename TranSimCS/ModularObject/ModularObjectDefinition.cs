using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;

namespace TranSimCS.ModularObject {
    public sealed class ModularObjectDefinition {
        public required string Id { get; init; }
        public required Type ObjectType { get; init; }

        public required ObjectFactory Factory { get; init; }

        //public IPositionDefinition? Position { get; init; }
        //public IMeshDefinition? Mesh { get; init; }
        //public ISimulationDefinition? Simulation { get; init; }
        //public ISerializationDefinition? Serialization { get; init; }

        public required ObjectIndexDefinition Index { get; init; }
    }
}

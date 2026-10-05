using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace TranSimCS.ModularObject {
    public static class ModularObjectEngine {
        internal static readonly Dictionary<string, ModularObjectDefinition> _definitions = new();
        internal void GenerateDefinitions() {
            var modularObjectTypes = AppDomain.CurrentDomain.GetAssemblies()
                .SelectMany(assembly => assembly.GetTypes())
                .Where(type => type.IsSubclassOf(typeof(ModularObject)) && !type.IsAbstract);
            foreach (var type in modularObjectTypes) {
                var attribute = type.GetCustomAttributes(typeof(ModularObjectDefinitionAttribute), false)
                    .FirstOrDefault() as ModularObjectDefinitionAttribute;
                if (attribute != null) {
                    var definition = new ModularObjectDefinition {
                        Id = attribute.Id,
                        ObjectType = type,
                        Factory = new ObjectFactory(type),
                        Index = new ObjectIndexDefinition()
                    };
                    _definitions[definition.Id] = definition;
                }
            }

        }
    }
}

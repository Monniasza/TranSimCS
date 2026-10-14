using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.CodeAnalysis;

namespace TranSimCompiler {
    public static class ModularObjectDiagnosticDescriptors {
        public static DiagnosticDescriptor CreateDescriptor(string id, string title, string messageFormat, string category, DiagnosticSeverity severity) {
            return new DiagnosticDescriptor(id, title, messageFormat, category, severity, isEnabledByDefault: true);
        }

        public static readonly DiagnosticDescriptor MissingModularObjectDefinitionAttribute = CreateDescriptor(
                "TRANSIM001",
                "Missing ModularObjectDefinitionAttribute",
                "The class '{0}' inherits from ModularObject but does not have a ModularObjectDefinitionAttribute.",
                "ModularObject",
                DiagnosticSeverity.Warning
            );
        public static readonly DiagnosticDescriptor DuplicateModularObjectDefinitionId = CreateDescriptor(
                "TRANSIM002",
                "Duplicate ModularObjectDefinition Id",
                "The ModularObjectDefinition Id '{0}' is already defined for another class.",
                "ModularObject",
                DiagnosticSeverity.Error
            );
        public static readonly DiagnosticDescriptor InvalidModularObjectDefinitionId = CreateDescriptor(
                "TRANSIM003",
                "Invalid ModularObjectDefinition Id",
                "The ModularObjectDefinition Id '{0}' is invalid. It must be a non-empty string.",
                "ModularObject",
                DiagnosticSeverity.Error
            );
        public static readonly DiagnosticDescriptor InvalidModularObjectDefinitionType = CreateDescriptor(
                "TRANSIM004",
                "Invalid ModularObjectDefinition Type",
                "The ModularObjectDefinition Type '{0}' is invalid. It must be a subclass of ModularObject.",
                "ModularObject",
                DiagnosticSeverity.Error
            );
        public static readonly DiagnosticDescriptor InvalidModularObjectDefinitionFactory = CreateDescriptor(
                "TRANSIM005",
                "Invalid ModularObjectDefinition Factory",
                "The ModularObjectDefinition Factory for '{0}' is invalid. It must be a valid ObjectFactory.",
                "ModularObject",
                DiagnosticSeverity.Error
            );
    }
}

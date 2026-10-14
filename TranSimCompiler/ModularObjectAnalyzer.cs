using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using TranSimCS.ModularObject;

namespace TranSimCompiler{
    [DiagnosticAnalyzer(LanguageNames.CSharp, LanguageNames.VisualBasic, LanguageNames.FSharp)]
    public class ModularObjectAnalyzer: DiagnosticAnalyzer {

        public override ImmutableArray<Microsoft.CodeAnalysis.DiagnosticDescriptor> SupportedDiagnostics => throw new NotImplementedException();

        override public void Initialize(AnalysisContext context) {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterCompilationStartAction(AnalyzeCompilationStart);
            context.RegisterSyntaxNodeAction(AnalyzeClassDeclaration, Microsoft.CodeAnalysis.CSharp.SyntaxKind.ClassDeclaration);
            context.RegisterCompilationAction(AnalyzeCompilationEnd);
        }

        

        private Dictionary<string, INamedTypeSymbol> _modularObjectTypes = [];
        private void AnalyzeCompilationStart(CompilationStartAnalysisContext context) {
            _modularObjectTypes.Clear();
        }
        private void AnalyzeCompilationEnd(CompilationAnalysisContext context) {
            throw new NotImplementedException();
        }


        private void AnalyzeClassDeclaration(SyntaxNodeAnalysisContext context) {
            Debug.Assert(context.Node is ClassDeclarationSyntax, "Fed a non-class node");
            var classDeclaration = (ClassDeclarationSyntax)context.Node;
            var classSymbol = context.SemanticModel.GetDeclaredSymbol(classDeclaration) as INamedTypeSymbol;
            if (classSymbol != null && classSymbol.BaseType != null && classSymbol.BaseType.Name == "ModularObject") {
                var attributeData = classSymbol.GetAttributes().FirstOrDefault(attr => attr.AttributeClass.Name == "ModularObjectDefinitionAttribute");
                if (attributeData == null) {
                    var diagnostic = Diagnostic.Create(
                        ModularObjectDiagnosticDescriptors.MissingModularObjectDefinitionAttribute,
                        classDeclaration.Identifier.GetLocation(),
                        classSymbol.Name
                    );
                    context.ReportDiagnostic(diagnostic);
                } else {
                    if(attributeData.ConstructorArguments.Length == 0 || attributeData.ConstructorArguments[0].Value is not string id || string.IsNullOrWhiteSpace(id)) {
                        var diagnostic = Diagnostic.Create(
                            ModularObjectDiagnosticDescriptors.InvalidModularObjectDefinitionId,
                            classDeclaration.Identifier.GetLocation(),
                            classSymbol.Name
                        );
                        context.ReportDiagnostic(diagnostic);
                    } else if (_modularObjectTypes.ContainsKey(id)) {
                        var diagnostic = Diagnostic.Create(
                            ModularObjectDiagnosticDescriptors.DuplicateModularObjectDefinitionId,
                            classDeclaration.Identifier.GetLocation(),
                            classSymbol.Name,
                            id
                        );
                        context.ReportDiagnostic(diagnostic);
                    } else {
                        _modularObjectTypes[id] = classSymbol;
                    }
                }
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace StoryGraphKit.Generators;

/// <summary>Build the consumer's command catalog and direct calls in the same compilation.</summary>
[Generator(LanguageNames.CSharp)]
public sealed class StoryCommandGenerator : IIncrementalGenerator
{
    static readonly DiagnosticDescriptor InvalidId = Rule("SGCMD001", "Invalid story command ID", "Story command '{0}' requires a nonempty constant ID");
    static readonly DiagnosticDescriptor DuplicateId = Rule("SGCMD002", "Duplicate story command", "Story command ID '{0}' is declared more than once");
    static readonly DiagnosticDescriptor InvalidSignature = Rule("SGCMD003", "Unsupported story command signature", "Story command '{0}': {1}");
    static readonly DiagnosticDescriptor InvalidQuery = Rule("SGCMD004", "Unsupported story query", "Story query '{0}' must return a value synchronously");
    static readonly DiagnosticDescriptor Inaccessible = Rule("SGCMD005", "Inaccessible story command", "Story command '{0}' and its containing types must be accessible to generated code (public or internal)");
    static readonly DiagnosticDescriptor InvalidParameter = Rule("SGCMD006", "Unsupported story command parameter", "Story command '{0}' parameter '{1}' has unsupported type '{2}'");

    static DiagnosticDescriptor Rule(string id, string title, string message) =>
        new DiagnosticDescriptor(id, title, message, "StoryGraph", DiagnosticSeverity.Error, true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var commands = context.SyntaxProvider.ForAttributeWithMetadataName(
            "StoryGraphKit.StoryCallableAttribute",
            static (node, _) => node is MethodDeclarationSyntax,
            static (ctx, _) => new Command((IMethodSymbol)ctx.TargetSymbol, ctx.Attributes[0]));
        context.RegisterSourceOutput(commands.Collect(), static (output, methods) => Emit(output, methods));
    }

    sealed class Command
    {
        internal readonly IMethodSymbol Method;
        internal readonly string Id, Help, Preview;
        internal readonly bool Query, Listed;
        internal Command(IMethodSymbol method, AttributeData attribute)
        {
            Method = method;
            Id = attribute.ConstructorArguments.Length > 0 ? attribute.ConstructorArguments[0].Value as string ?? "" : "";
            Query = attribute.ConstructorArguments.Length > 1 && attribute.ConstructorArguments[1].Value is true;
            Help = attribute.NamedArguments.FirstOrDefault(p => p.Key == "Help").Value.Value as string ?? "";
            Preview = attribute.NamedArguments.FirstOrDefault(p => p.Key == "Preview").Value.Value as string ?? "";
            Listed = !(attribute.NamedArguments.FirstOrDefault(p => p.Key == "Listed").Value.Value is false);
        }
    }

    static string TypeName(ITypeSymbol type) => type.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    static string Name(ISymbol symbol) => "@" + symbol.Name;
    static string Literal(string value) => SymbolDisplay.FormatLiteral(value, true);
    static bool Named(ITypeSymbol type, string fullName) => type.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString() == fullName;
    static bool Derives(ITypeSymbol type, string fullName)
    {
        for (var current = type as INamedTypeSymbol; current != null; current = current.BaseType)
            if (current.ToDisplayString() == fullName) return true;
        return false;
    }
    static bool Special(IParameterSymbol parameter) => Named(parameter.Type, "System.Threading.CancellationToken") || Named(parameter.Type, "StoryGraphKit.StoryInvocationContext");
    static bool TaskType(ITypeSymbol type) => Derives(type, "System.Threading.Tasks.Task");
    static bool GenericTask(ITypeSymbol type)
    {
        for (var current = type as INamedTypeSymbol; current != null; current = current.BaseType)
            if (current.IsGenericType && current.ConstructedFrom.ToDisplayString() == "System.Threading.Tasks.Task<TResult>") return true;
        return false;
    }
    static bool Accessible(INamedTypeSymbol type)
    {
        for (var current = type; current != null; current = current.ContainingType)
            if (current.IsFileLocal || current.DeclaredAccessibility != Accessibility.Public && current.DeclaredAccessibility != Accessibility.Internal && current.DeclaredAccessibility != Accessibility.ProtectedOrInternal)
                return false;
        return true;
    }
    static bool Supported(ITypeSymbol type) =>
        type.SpecialType is SpecialType.System_String or SpecialType.System_Boolean or SpecialType.System_Int32 or SpecialType.System_Single or SpecialType.System_Double ||
        type.TypeKind == TypeKind.Enum || type.TypeKind == TypeKind.Interface || Derives(type, "Godot.Resource") || Named(type, "Godot.Vector2") || Named(type, "Godot.Color");

    static void Emit(SourceProductionContext output, ImmutableArray<Command> methods)
    {
        var commands = methods.OrderBy(command => command.Id, StringComparer.Ordinal).ThenBy(command => command.Method.ToDisplayString(), StringComparer.Ordinal).ToArray();
        var duplicateIds = new HashSet<string>(commands.GroupBy(command => command.Id, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key), StringComparer.Ordinal);
        var valid = new List<Command>();
        foreach (var command in commands)
        {
            var method = command.Method;
            var location = method.Locations.FirstOrDefault();
            bool rejected = false;
            void Report(DiagnosticDescriptor descriptor, params object[] arguments)
            {
                output.ReportDiagnostic(Diagnostic.Create(descriptor, location, arguments));
                rejected = true;
            }
            if (string.IsNullOrWhiteSpace(command.Id)) Report(InvalidId, method.Name);
            if (duplicateIds.Contains(command.Id)) Report(DuplicateId, command.Id);
            if (method.DeclaredAccessibility != Accessibility.Public || !Accessible(method.ContainingType)) Report(Inaccessible, command.Id);
            if (method.IsGenericMethod || HasGenericContainer(method.ContainingType) || method.Parameters.Any(parameter => parameter.RefKind != RefKind.None) || method.ReturnsByRef || method.ReturnsByRefReadonly || method.IsAbstract || method.ReturnType.IsRefLikeType || method.ReturnType.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer)
                Report(InvalidSignature, command.Id, "generic, abstract, ref/out/in, pointer and ref-like signatures are not supported");
            if (!method.IsStatic && !Derives(method.ContainingType, "Godot.GodotObject")) Report(InvalidSignature, command.Id, "instance providers must derive from GodotObject");
            if (Named(method.ReturnType, "System.Threading.Tasks.ValueTask") || method.ReturnType is INamedTypeSymbol returnType && returnType.ConstructedFrom.ToDisplayString() == "System.Threading.Tasks.ValueTask<TResult>")
                Report(InvalidSignature, command.Id, "use Task for an asynchronous story command");
            if (command.Query && (method.ReturnsVoid || TaskType(method.ReturnType))) Report(InvalidQuery, command.Id);
            if (method.IsAsync && method.ReturnsVoid) Report(InvalidSignature, command.Id, "async void cannot be awaited; return Task");
            foreach (var parameter in method.Parameters)
                if (!Special(parameter) && !Supported(parameter.Type)) Report(InvalidParameter, command.Id, parameter.Name, parameter.Type.ToDisplayString());
            if (!rejected) valid.Add(command);
        }

        var source = new StringBuilder("// <auto-generated/>\n#nullable enable\nnamespace StoryGraphKit;\npublic static partial class StoryCommandRegistry\n{\n");
        source.AppendLine("    private static partial global::System.Collections.Generic.Dictionary<string, Signature> Build()");
        source.AppendLine("    {\n        var commands = new global::System.Collections.Generic.Dictionary<string, Signature>(global::System.StringComparer.Ordinal);");
        for (int index = 0; index < valid.Count; index++)
        {
            var command = valid[index];
            var method = command.Method;
            var provider = TypeName(method.ContainingType);
            source.Append("        commands.Add(").Append(Literal(command.Id)).Append(", new Signature(typeof(").Append(provider).Append("), typeof(").Append(TypeName(method.ReturnType)).Append("), ")
                .Append(method.IsStatic ? "true" : "false").Append(", ").Append(command.Query ? "true" : "false").Append(", ").Append(command.Listed ? "true" : "false").Append(", new Parameter[] { ");
            foreach (var parameter in method.Parameters)
                source.Append("new Parameter(").Append(Literal(parameter.Name)).Append(", typeof(").Append(TypeName(parameter.Type)).Append(")), ");
            source.Append("}, ").Append(method.IsStatic ? "static _ => false" : "static value => value is " + provider)
                .Append(", Invoke_").Append(index).Append(", ").Append(Literal(command.Help)).Append(", ").Append(Literal(command.Preview)).AppendLine("));");
        }
        source.AppendLine("        return commands;\n    }");
        for (int index = 0; index < valid.Count; index++)
        {
            var method = valid[index].Method;
            bool task = TaskType(method.ReturnType);
            source.Append("    static ").Append(task ? "async " : "").Append("global::System.Threading.Tasks.ValueTask<object?> Invoke_").Append(index)
                .AppendLine("(global::Godot.GodotObject? target, StoryCall call, global::System.Threading.CancellationToken cancellation, StoryInvocationContext? context)");
            source.AppendLine("    {");
            int argumentIndex = 0;
            var arguments = method.Parameters.Select(parameter => Named(parameter.Type, "System.Threading.CancellationToken") ? "cancellation" :
                Named(parameter.Type, "StoryGraphKit.StoryInvocationContext") ? "context ?? throw new global::System.InvalidOperationException(\"Host invocation context is required.\")" :
                "(" + TypeName(parameter.Type) + ")ConvertArgument(call.Arguments[" + argumentIndex++ + "], typeof(" + TypeName(parameter.Type) + "))");
            string target = method.IsStatic ? TypeName(method.ContainingType) : "((" + TypeName(method.ContainingType) + ")target!)";
            string invocation = target + "." + Name(method) + "(" + string.Join(", ", arguments) + ")";
            if (task)
            {
                if (GenericTask(method.ReturnType)) source.Append("        return await ").Append(invocation).AppendLine(".WaitAsync(cancellation);");
                else source.Append("        await ").Append(invocation).AppendLine(".WaitAsync(cancellation);\n        return null;");
            }
            else if (method.ReturnsVoid) source.Append("        ").Append(invocation).AppendLine(";\n        return new global::System.Threading.Tasks.ValueTask<object?>((object?)null);");
            else source.Append("        return new global::System.Threading.Tasks.ValueTask<object?>((object?)").Append(invocation).AppendLine(");");
            source.AppendLine("    }");
        }
        source.AppendLine("}");
        output.AddSource("StoryGraph.Commands.g.cs", SourceText.From(source.ToString(), Encoding.UTF8));
    }

    static bool HasGenericContainer(INamedTypeSymbol type)
    {
        for (var current = type; current != null; current = current.ContainingType)
            if (current.IsGenericType) return true;
        return false;
    }
}

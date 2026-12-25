using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;

namespace TlaLink;

internal static class LeanCilMetadata
{
    internal static int Token(string assembly, IMethodSymbol source)
    {
        using FileStream stream = File.OpenRead(assembly);
        using PEReader image = new(stream);
        MetadataReader metadata = image.GetMetadataReader();
        Types types = new();
        List<int> matches = [];
        foreach (TypeDefinitionHandle owner in metadata.TypeDefinitions)
        {
            if (types.GetTypeFromDefinition(metadata, owner, 0) != Name(source.ContainingType.OriginalDefinition))
                continue;
            foreach (MethodDefinitionHandle handle in metadata.GetTypeDefinition(owner).GetMethods())
            {
                MethodDefinition method = metadata.GetMethodDefinition(handle);
                if (metadata.GetString(method.Name) != source.MetadataName) continue;
                MethodSignature<string> signature = method.DecodeSignature(types, null);
                if (signature.GenericParameterCount == source.Arity &&
                    signature.Header.IsInstance == !source.IsStatic &&
                    signature.ReturnType == Name(source.ReturnType) +
                        (source.ReturnsByRef || source.ReturnsByRefReadonly ? "&" : "") &&
                    signature.ParameterTypes.SequenceEqual(source.Parameters.Select(p =>
                        Name(p.Type) + (p.RefKind == RefKind.None ? "" : "&"))))
                    matches.Add(MetadataTokens.GetToken(handle));
            }
        }
        return matches.Count == 1 ? matches[0] : throw new InputException(ErrorCode.InvalidWorkflowInput,
            "Source method must match exactly one compiled method signature: " + source.GetDocumentationCommentId());
    }

    private static string Name(ITypeSymbol type) => type switch {
        IArrayTypeSymbol a => Name(a.ElementType) + "[" + new string(',', a.Rank - 1) + "]",
        IPointerTypeSymbol p => Name(p.PointedAtType) + "*",
        ITypeParameterSymbol p => (p.TypeParameterKind == TypeParameterKind.Method ? "!!" : "!") + p.Ordinal,
        INamedTypeSymbol n => (n.ContainingType != null ? Name(n.ContainingType.OriginalDefinition) + "/" :
            n.ContainingNamespace.IsGlobalNamespace ? "" : n.ContainingNamespace.ToDisplayString() + ".") +
            n.MetadataName + (!SymbolEqualityComparer.Default.Equals(n, n.OriginalDefinition)
                ? "<" + string.Join(",", n.TypeArguments.Select(Name)) + ">" : ""),
        _ => throw new InputException(ErrorCode.InvalidWorkflowInput, "Unsupported source signature type: " + type)
    };

    private sealed class Types : ISignatureTypeProvider<string, object?>
    {
        public string GetArrayType(string elementType, ArrayShape shape) =>
            shape.Rank is > 0 and <= 32 ? elementType + "[" + new string(',', shape.Rank - 1) + "]" :
                throw new InputException(ErrorCode.InvalidWorkflowInput, "Invalid compiled array rank.");
        public string GetByReferenceType(string elementType) => elementType + "&";
        public string GetFunctionPointerType(MethodSignature<string> signature) =>
            throw new InputException(ErrorCode.InvalidWorkflowInput, "Function pointer signatures are unsupported.");
        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) =>
            genericType + "<" + string.Join(",", typeArguments) + ">";
        public string GetGenericMethodParameter(object? genericContext, int index) => "!!" + index;
        public string GetGenericTypeParameter(object? genericContext, int index) => "!" + index;
        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) =>
            throw new InputException(ErrorCode.InvalidWorkflowInput,
                "Custom-modifier source signatures require explicit support: " + modifier);
        public string GetPinnedType(string elementType) => elementType;
        public string GetPointerType(string elementType) => elementType + "*";
        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => "System." + typeCode;
        public string GetSZArrayType(string elementType) => elementType + "[]";
        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
        {
            TypeDefinition type = reader.GetTypeDefinition(handle);
            string prefix = type.GetDeclaringType().IsNil ? reader.GetString(type.Namespace) :
                GetTypeFromDefinition(reader, type.GetDeclaringType(), 0);
            return prefix.Length == 0 ? reader.GetString(type.Name) :
                prefix + (type.GetDeclaringType().IsNil ? "." : "/") + reader.GetString(type.Name);
        }
        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            TypeReference type = reader.GetTypeReference(handle);
            bool nested = type.ResolutionScope.Kind == HandleKind.TypeReference;
            string prefix = nested ? GetTypeFromReference(reader, (TypeReferenceHandle)type.ResolutionScope, 0) :
                reader.GetString(type.Namespace);
            return prefix.Length == 0 ? reader.GetString(type.Name) :
                prefix + (nested ? "/" : ".") + reader.GetString(type.Name);
        }
        public string GetTypeFromSpecification(MetadataReader reader, object? genericContext,
            TypeSpecificationHandle handle, byte rawTypeKind) =>
            reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
    }
}

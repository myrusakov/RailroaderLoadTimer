using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Collections.Immutable;
using System.Text.RegularExpressions;

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: MetadataInspector <assembly> <regex>");
    return 2;
}

using var stream = File.OpenRead(args[0]);
using var pe = new PEReader(stream);
var reader = pe.GetMetadataReader();
var pattern = new Regex(args[1], RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
var typeOnly = args.Skip(2).Any(arg => arg == "--type-only");
var referencesOnly = args.Skip(2).Any(arg => arg == "--refs");
var typeNames = new TypeNameProvider();

if (referencesOnly)
{
    foreach (var handle in reader.MemberReferences)
    {
        var member = reader.GetMemberReference(handle);
        var parentName = EntityName(reader, member.Parent, typeNames);
        var memberName = reader.GetString(member.Name);
        var qualifiedName = parentName + "." + memberName;
        if (pattern.IsMatch(qualifiedName))
            Console.WriteLine(qualifiedName);
    }

    return 0;
}

foreach (var handle in reader.TypeDefinitions)
{
    var type = reader.GetTypeDefinition(handle);
    var ns = reader.GetString(type.Namespace);
    var name = reader.GetString(type.Name);
    var fullName = string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";

    var memberNames = type.GetFields()
        .Select(h => reader.GetString(reader.GetFieldDefinition(h).Name))
        .Concat(type.GetMethods().Select(h => reader.GetString(reader.GetMethodDefinition(h).Name)))
        .Concat(type.GetProperties().Select(h => reader.GetString(reader.GetPropertyDefinition(h).Name)))
        .ToArray();

    if (!pattern.IsMatch(fullName) && (typeOnly || !memberNames.Any(pattern.IsMatch)))
        continue;

    Console.WriteLine($"TYPE {fullName}");
    foreach (var fieldHandle in type.GetFields())
    {
        var field = reader.GetFieldDefinition(fieldHandle);
        Console.WriteLine($"  FIELD {field.DecodeSignature(typeNames, null)} {reader.GetString(field.Name)} [{field.Attributes}]");
    }

    foreach (var propertyHandle in type.GetProperties())
    {
        var property = reader.GetPropertyDefinition(propertyHandle);
        var signature = property.DecodeSignature(typeNames, null);
        Console.WriteLine($"  PROP  {signature.ReturnType} {reader.GetString(property.Name)} [{property.Attributes}]");
    }

    foreach (var methodHandle in type.GetMethods())
    {
        var method = reader.GetMethodDefinition(methodHandle);
        var signature = method.DecodeSignature(typeNames, null);
        var parameterNames = method.GetParameters()
            .Select(h => reader.GetParameter(h))
            .Where(p => p.SequenceNumber > 0)
            .OrderBy(p => p.SequenceNumber)
            .Select(p => reader.GetString(p.Name))
            .ToArray();
        var parameters = signature.ParameterTypes.Select((p, index) =>
            index < parameterNames.Length && !string.IsNullOrEmpty(parameterNames[index])
                ? $"{p} {parameterNames[index]}"
                : p);
        Console.WriteLine($"  METH  {signature.ReturnType} {reader.GetString(method.Name)}({string.Join(", ", parameters)}) [{method.Attributes}]");
    }
}

return 0;

static string EntityName(MetadataReader reader, EntityHandle handle, TypeNameProvider provider)
{
    switch (handle.Kind)
    {
        case HandleKind.TypeReference:
            var reference = reader.GetTypeReference((TypeReferenceHandle)handle);
            var referenceNamespace = reader.GetString(reference.Namespace);
            var referenceName = reader.GetString(reference.Name);
            return string.IsNullOrEmpty(referenceNamespace)
                ? referenceName
                : referenceNamespace + "." + referenceName;
        case HandleKind.TypeDefinition:
            var definition = reader.GetTypeDefinition((TypeDefinitionHandle)handle);
            var definitionNamespace = reader.GetString(definition.Namespace);
            var definitionName = reader.GetString(definition.Name);
            return string.IsNullOrEmpty(definitionNamespace)
                ? definitionName
                : definitionNamespace + "." + definitionName;
        case HandleKind.TypeSpecification:
            return reader.GetTypeSpecification((TypeSpecificationHandle)handle)
                .DecodeSignature(provider, null);
        default:
            return handle.Kind.ToString();
    }
}

sealed class TypeNameProvider : ISignatureTypeProvider<string, object?>
{
    public string GetArrayType(string elementType, ArrayShape shape) => $"{elementType}[{new string(',', Math.Max(0, shape.Rank - 1))}]";
    public string GetByReferenceType(string elementType) => $"ref {elementType}";
    public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";
    public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => $"{genericType}<{string.Join(", ", typeArguments)}>";
    public string GetGenericMethodParameter(object? genericContext, int index) => $"!!{index}";
    public string GetGenericTypeParameter(object? genericContext, int index) => $"!{index}";
    public string GetModifiedType(string modifierType, string unmodifiedType, bool isRequired) => unmodifiedType;
    public string GetPinnedType(string elementType) => elementType;
    public string GetPointerType(string elementType) => $"{elementType}*";
    public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode switch
    {
        PrimitiveTypeCode.Void => "void",
        PrimitiveTypeCode.Boolean => "bool",
        PrimitiveTypeCode.Byte => "byte",
        PrimitiveTypeCode.SByte => "sbyte",
        PrimitiveTypeCode.Int16 => "short",
        PrimitiveTypeCode.UInt16 => "ushort",
        PrimitiveTypeCode.Int32 => "int",
        PrimitiveTypeCode.UInt32 => "uint",
        PrimitiveTypeCode.Int64 => "long",
        PrimitiveTypeCode.UInt64 => "ulong",
        PrimitiveTypeCode.Single => "float",
        PrimitiveTypeCode.Double => "double",
        PrimitiveTypeCode.Char => "char",
        PrimitiveTypeCode.String => "string",
        PrimitiveTypeCode.Object => "object",
        PrimitiveTypeCode.IntPtr => "nint",
        PrimitiveTypeCode.UIntPtr => "nuint",
        PrimitiveTypeCode.TypedReference => "TypedReference",
        _ => typeCode.ToString()
    };
    public string GetSZArrayType(string elementType) => $"{elementType}[]";
    public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
    {
        var type = reader.GetTypeDefinition(handle);
        var ns = reader.GetString(type.Namespace);
        var name = reader.GetString(type.Name);
        return string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
    }
    public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
    {
        var type = reader.GetTypeReference(handle);
        var ns = reader.GetString(type.Namespace);
        var name = reader.GetString(type.Name);
        return string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
    }
    public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) =>
        reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
    public string GetTypeFromSerializedName(string name) => name;
    public string GetUnsupportedSignatureType(byte rawTypeKind) => $"unsupported(0x{rawTypeKind:X2})";
}

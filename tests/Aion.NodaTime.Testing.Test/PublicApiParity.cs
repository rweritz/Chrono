using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using global::NodaTime;

namespace Aion.NodaTime.Testing.Test;

internal static class PublicApiParity
{
    private static readonly string ZonedPointKey = TypeKey(typeof(ZonedTimeSeriesPoint<>), Side.NodaTime);

    internal readonly record struct ApiPair(
        IReadOnlyCollection<Type> Native, IReadOnlyCollection<Type> NodaTime)
    {
        internal ApiPair(Assembly native, Assembly nodaTime)
            : this(native.GetExportedTypes(), nodaTime.GetExportedTypes())
        {
        }
    }

    internal enum Side { Native, NodaTime }

    internal readonly record struct Difference(Side Side, string Type, string? Signature = null)
    {
        public override string ToString() => $"{Side}: {Type}" + (Signature is null ? " (type only)" : $" :: {Signature}");
    }

    internal readonly record struct AllowedDifference(Difference Difference, string Reason);

    internal static IReadOnlyList<string> Check(
        IReadOnlyList<Difference> differences, IReadOnlyList<AllowedDifference> exceptions)
    {
        var outstanding = exceptions.ToDictionary(entry => entry.Difference, entry => entry.Reason);
        var errors = new List<string>();
        foreach (var difference in differences)
            if (!outstanding.Remove(difference))
                errors.Add($"Unlisted difference: {difference}");
        foreach (var (difference, reason) in outstanding)
            errors.Add($"Stale exception: {difference} ({reason})");
        return errors;
    }

    internal static IReadOnlyList<Difference> Compare(params ApiPair[] pairs)
    {
        var typeNames = pairs.SelectMany(pair => pair.Native.Select(type => (type, Side.Native))
                .Concat(pair.NodaTime.Select(type => (type, Side.NodaTime))))
            .ToDictionary(item => item.type, item => TypeKey(item.type, item.Item2));
        var timestampTypes = TimestampTypes(pairs.SelectMany(pair => pair.Native));
        var signatures = new Signatures(typeNames);
        var zonedPointSignatures = new Signatures(typeNames, comparingZonedPoint: true);
        var differences = new List<Difference>();
        foreach (var pair in pairs)
        {
            var native = pair.Native.ToDictionary(type => TypeKey(type, Side.Native));
            var noda = pair.NodaTime.ToDictionary(type => TypeKey(type, Side.NodaTime));

            // Native points can represent both projections. Check their shape against both NodaTime point types.
            if (native.TryGetValue(TypeKey(typeof(TimeSeriesPoint<>), Side.Native), out var point))
                native.Add(ZonedPointKey, point);

            differences.AddRange(native.Where(item => !noda.ContainsKey(item.Key)
                    && timestampTypes.Contains(item.Value))
                .Select(item => new Difference(Side.Native, item.Key)));
            differences.AddRange(noda.Keys.Except(native.Keys).Select(key => new Difference(Side.NodaTime, key)));
            foreach (var key in native.Keys.Intersect(noda.Keys))
            {
                var formatter = key == ZonedPointKey ? zonedPointSignatures : signatures;
                var nativeSignatures = formatter.For(native[key], Side.Native).ToHashSet(StringComparer.Ordinal);
                var nodaSignatures = formatter.For(noda[key], Side.NodaTime).ToHashSet(StringComparer.Ordinal);
                differences.AddRange(nativeSignatures.Except(nodaSignatures)
                    .Select(signature => new Difference(Side.Native, key, signature)));
                differences.AddRange(nodaSignatures.Except(nativeSignatures)
                    .Select(signature => new Difference(Side.NodaTime, key, signature)));
            }
        }

        return differences.OrderBy(diff => diff.Type, StringComparer.Ordinal).ThenBy(diff => diff.Side)
            .ThenBy(diff => diff.Signature, StringComparer.Ordinal).ToArray();
    }

    private const BindingFlags PublicDeclared =
        BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static HashSet<Type> TimestampTypes(IEnumerable<Type> nativeTypes)
    {
        var dependents = new Dictionary<Type, List<Type>>();
        foreach (var type in nativeTypes)
        {
            foreach (var dependency in ReferencedTypes(type).SelectMany(TypeParts).Distinct())
            {
                if (!dependents.TryGetValue(dependency, out var types))
                    dependents.Add(dependency, types = []);
                types.Add(type);
            }
        }

        var pending = new Queue<Type>(dependents.Keys.Where(IsTimestamp));
        var reachable = new HashSet<Type>();
        while (pending.TryDequeue(out var dependency))
        {
            if (reachable.Add(dependency) && dependents.TryGetValue(dependency, out var types))
                foreach (var type in types)
                    pending.Enqueue(type);
        }
        return reachable;
    }

    private static IEnumerable<Type> ReferencedTypes(Type type)
    {
        if (type.BaseType is { } baseType)
            yield return baseType;
        foreach (var referenced in PublicInterfaces(type).Concat(GenericConstraints(type.GetGenericArguments())))
            yield return referenced;
        foreach (var member in type.GetMembers(PublicDeclared))
        {
            IEnumerable<Type> references = member switch
            {
                MethodInfo method => Parameters(method.GetParameters())
                    .Concat(GenericConstraints(method.GetGenericArguments())).Append(method.ReturnType),
                ConstructorInfo constructor => Parameters(constructor.GetParameters()),
                PropertyInfo property => Parameters(property.GetIndexParameters()).Append(property.PropertyType),
                FieldInfo field => [field.FieldType],
                EventInfo @event => [@event.EventHandlerType!],
                Type nested => [nested],
                _ => []
            };
            foreach (var referenced in references)
                yield return referenced;
        }

        static IEnumerable<Type> Parameters(ParameterInfo[] parameters) => parameters.Select(parameter => parameter.ParameterType);
        static IEnumerable<Type> GenericConstraints(Type[] parameters) =>
            parameters.SelectMany(parameter => parameter.GetGenericParameterConstraints());
    }

    private static IEnumerable<Type> PublicInterfaces(Type type) =>
        type.GetInterfaces().Where(implemented => implemented.IsVisible);

    private static IEnumerable<Type> TypeParts(Type type)
    {
        if (type.HasElementType)
            return TypeParts(type.GetElementType()!);
        if (type.IsFunctionPointer)
            return type.GetFunctionPointerParameterTypes().Append(type.GetFunctionPointerReturnType()).SelectMany(TypeParts);
        return type.IsConstructedGenericType
            ? type.GetGenericArguments().SelectMany(TypeParts).Append(type.GetGenericTypeDefinition())
            : [type];
    }

    private static bool IsTimestamp(Type type) =>
        type == typeof(DateTimeOffset) || type == typeof(TimeZoneInfo) || type == typeof(DateOnly)
        || type == typeof(Instant) || type == typeof(DateTimeZone) || type == typeof(LocalDate)
        || type == typeof(ZonedDateTime);

    private static string TypeKey(Type type, Side side)
    {
        if (type.IsConstructedGenericType)
            type = type.GetGenericTypeDefinition();

        if (side == Side.Native)
            return type.FullName!;

        var name = Regex.Replace(type.Name, "Noda(?=[A-Z])", "");
        if (type.DeclaringType is { } declaringType)
            return $"{TypeKey(declaringType, side)}+{name}";

        const string companionNamespace = "Aion.NodaTime";
        var ns = type.Namespace;
        if (type.Assembly.GetName().Name is "Aion.NodaTime" or "Aion.NodaTime.Testing"
            && (ns == companionNamespace || ns?.StartsWith(companionNamespace + ".", StringComparison.Ordinal) == true))
            ns = "Aion" + ns[companionNamespace.Length..];

        if (type.FullName == "Aion.NodaTime.InstantExtensions")
            name = "GranularityGrid";
        return ns is null ? name : $"{ns}.{name}";
    }

    private sealed class Signatures(IReadOnlyDictionary<Type, string> typeNames, bool comparingZonedPoint = false)
    {
        private readonly NullabilityInfoContext _nullability = new();

        internal IEnumerable<string> For(Type type, Side side)
        {
            var kind = type.IsInterface ? "interface"
                : type.IsEnum ? "enum"
                : type.IsValueType ? type.IsDefined(typeof(IsReadOnlyAttribute)) ? "readonly struct" : "struct"
                : type.IsAbstract && type.IsSealed ? "static class"
                : type.IsSealed ? "sealed class"
                : type.IsAbstract ? "abstract class" : "class";
            yield return $"type: {kind}{Constraints(type.GetGenericArguments())}";
            if (type.BaseType is { } baseType)
                yield return $"base: {TypeName(baseType)}";
            foreach (var implemented in PublicInterfaces(type))
                yield return $"interface: {TypeName(implemented)}";
            foreach (var member in type.GetMembers(PublicDeclared))
            {
                switch (member)
                {
                    case ConstructorInfo constructor:
                        foreach (var call in Calls(constructor.GetParameters()))
                            yield return $"constructor({call})";
                        break;
                    case MethodInfo method when !method.IsSpecialName || method.Name.StartsWith("op_", StringComparison.Ordinal):
                        var prefix = method.IsDefined(typeof(ExtensionAttribute)) ? "extension "
                            : method.IsStatic ? "static " : "";
                        var generics = method.GetGenericArguments();
                        var arity = generics.Length == 0 ? "" : $"``{generics.Length}";
                        var result = QualifiedType(method.ReturnParameter, _nullability.Create(method.ReturnParameter),
                            zonedReturn: side == Side.Native && method.Name == nameof(IReadOnlyTimeSeries<int>.GetZonedPoints));
                        foreach (var call in Calls(method.GetParameters()))
                            yield return $"{prefix}{method.Name}{arity}({call}) -> {result}{Constraints(generics)}";
                        break;
                    case PropertyInfo property:
                        var getter = property.GetMethod is { IsPublic: true } get ? get : null;
                        var setter = property.SetMethod is { IsPublic: true } set ? set : null;
                        var info = _nullability.Create(property);
                        var accessors = new List<string>(2);
                        if (getter is not null)
                            accessors.Add($"get: {QualifiedType(getter.ReturnParameter, info)}");
                        if (setter is not null)
                        {
                            var accessor = setter.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit))
                                ? "init" : "set";
                            accessors.Add($"{accessor}: {TypeName(property.PropertyType, info, write: true)}");
                        }
                        var propertyPrefix = (getter ?? setter)?.IsStatic == true ? "static " : "";
                        foreach (var call in Calls(property.GetIndexParameters()))
                            yield return $"{propertyPrefix}property {property.Name}({call}) {{ {string.Join("; ", accessors)} }}";
                        break;
                    case FieldInfo field:
                        var fieldPrefix = field.IsLiteral ? "const " : field.IsStatic ? "static " : "";
                        var readonlyPrefix = field.IsInitOnly ? "readonly " : "";
                        var value = field.IsLiteral ? $" = {Constant(field.GetRawConstantValue())}" : "";
                        yield return $"{fieldPrefix}{readonlyPrefix}field {field.Name}: {TypeName(field.FieldType, _nullability.Create(field))}{value}";
                        break;
                    case EventInfo @event:
                        var eventPrefix = (@event.AddMethod ?? @event.RemoveMethod)?.IsStatic == true ? "static " : "";
                        yield return $"{eventPrefix}event {@event.Name}: {TypeName(@event.EventHandlerType!, _nullability.Create(@event))}";
                        break;
                }
            }
        }

        // An optional call may omit a middle argument when a later argument is supplied by name.
        private IEnumerable<string> Calls(ParameterInfo[] parameters, int index = 0)
        {
            if (index == parameters.Length)
            {
                yield return "";
                yield break;
            }

            var parameter = parameters[index];
            var info = _nullability.Create(parameter);
            var variadic = parameter.IsDefined(typeof(ParamArrayAttribute))
                || parameter.IsDefined(typeof(ParamCollectionAttribute)) ? "params " : "";
            var supplied = $"{parameter.Name}: {variadic}{QualifiedType(parameter, info)}";
            var omitted = parameter.HasDefaultValue && parameter.RawDefaultValue is not null
                ? $"{parameter.Name} = {Constant(parameter.RawDefaultValue)}"
                : "";
            foreach (var tail in Calls(parameters, index + 1))
            {
                yield return Join(supplied, tail);
                if (parameter.IsOptional)
                    yield return Join(omitted, tail);
            }

            static string Join(string head, string tail) =>
                head.Length == 0 ? tail : tail.Length == 0 ? head : $"{head}, {tail}";
        }

        private string QualifiedType(ParameterInfo parameter, NullabilityInfo info, bool zonedReturn = false)
        {
            var type = parameter.ParameterType;
            if (!type.IsByRef)
                return TypeName(type, info, write: parameter.Position >= 0, zonedReturn: zonedReturn);

            var modifier = parameter.IsOut ? "out "
                : parameter.Position < 0 && parameter.GetRequiredCustomModifiers().Contains(typeof(System.Runtime.InteropServices.InAttribute))
                    ? "ref readonly "
                : parameter.IsIn ? "in " : "ref ";
            var element = type.GetElementType()!;
            var readable = TypeName(element, info);
            var writable = TypeName(element, info, write: true);
            return modifier + (parameter.IsIn ? writable : modifier == "ref " && readable != writable
                ? $"{readable} (write: {writable})"
                : readable);
        }

        private string TypeName(Type type, NullabilityInfo? info = null, bool write = false, bool zonedReturn = false)
        {
            if (Nullable.GetUnderlyingType(type) is { } underlying)
                return $"{TypeName(underlying, info, write, zonedReturn)}?";
            if (type.IsGenericParameter)
                return (type.DeclaringMethod is null ? "!" : "!!") + type.GenericParameterPosition + NullSuffix();
            if (type.IsArray)
                return $"{TypeName(type.GetElementType()!, info?.ElementType, write, zonedReturn)}"
                    + $"[{(type.IsSZArray ? "" : type.GetArrayRank() == 1 ? "*" : new string(',', type.GetArrayRank() - 1))}]"
                    + NullSuffix();
            if (type.IsPointer || type.IsByRef)
                return TypeName(type.GetElementType()!) + (type.IsPointer ? "*" : "&");
            if (type.IsFunctionPointer)
            {
                var convention = type.IsUnmanagedFunctionPointer ? " unmanaged" : "";
                var conventions = type.GetFunctionPointerCallingConventions().Select(item => item.Name);
                var parameters = type.GetFunctionPointerParameterTypes().Append(type.GetFunctionPointerReturnType());
                return $"delegate*{convention}[{string.Join(", ", conventions)}]<{string.Join(", ", parameters.Select(item => TypeName(item)))}>";
            }

            var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
            var name = definition == typeof(TimeSeriesPoint<>) && (comparingZonedPoint || zonedReturn) ? ZonedPointKey
                : definition == typeof(Instant) || (comparingZonedPoint && definition == typeof(ZonedDateTime))
                    ? typeof(DateTimeOffset).FullName!
                : definition == typeof(DateTimeZone) ? typeof(TimeZoneInfo).FullName!
                : definition == typeof(LocalDate) ? typeof(DateOnly).FullName!
                : typeNames.GetValueOrDefault(definition) ?? definition.FullName!;
            if (type.IsGenericType)
            {
                var arguments = type.GetGenericArguments().Select((argument, index) =>
                    TypeName(argument, info?.GenericTypeArguments.ElementAtOrDefault(index), write, zonedReturn));
                name += $"<{string.Join(", ", arguments)}>";
            }
            return name + NullSuffix();

            string NullSuffix() => type.IsValueType ? "" : (write ? info?.WriteState : info?.ReadState) switch
            {
                NullabilityState.Nullable => "?",
                NullabilityState.Unknown => "~",
                _ => ""
            };
        }

        private string Constraints(Type[] parameters) => string.Concat(parameters.Select(parameter =>
        {
            var flags = parameter.GenericParameterAttributes;
            var constraints = parameter.GetGenericParameterConstraints()
                .Where(type => type != typeof(ValueType))
                .Select(type => TypeName(type)).Order(StringComparer.Ordinal);
            var unmanaged = parameter.GetCustomAttributesData().Any(attribute =>
                attribute.AttributeType.FullName == "System.Runtime.CompilerServices.IsUnmanagedAttribute");
            return $" [!{parameter.GenericParameterPosition}: {flags}{(unmanaged ? ", unmanaged" : "")}{ConstraintNullability(parameter)}"
                + $"; {string.Join(", ", constraints)}]";
        }));

        private static string ConstraintNullability(Type parameter)
        {
            if (parameter.GenericParameterAttributes.HasFlag(GenericParameterAttributes.NotNullableValueTypeConstraint))
                return "";

            var annotation = NullableFlag(parameter, "NullableAttribute");
            for (var owner = (MemberInfo?)parameter.DeclaringMethod ?? parameter.DeclaringType;
                 annotation is null && owner is not null;
                 owner = owner.DeclaringType)
                annotation = NullableFlag(owner, "NullableContextAttribute");

            return (parameter.GenericParameterAttributes.HasFlag(GenericParameterAttributes.ReferenceTypeConstraint), annotation) switch
            {
                (true, 2) => ", nullable reference",
                (true, 1) => ", non-null reference",
                (false, 1) => ", notnull",
                _ => ""
            };
        }

        private static byte? NullableFlag(MemberInfo member, string attributeName)
        {
            var attribute = member.GetCustomAttributesData().FirstOrDefault(candidate =>
                candidate.AttributeType.FullName == $"System.Runtime.CompilerServices.{attributeName}");
            return attribute?.ConstructorArguments[0].Value switch
            {
                byte flag => flag,
                IReadOnlyList<CustomAttributeTypedArgument> { Count: > 0 } flags => (byte?)flags[0].Value,
                _ => null
            };
        }

        private static string Constant(object? value) => value switch
        {
            null => "null",
            string text => JsonSerializer.Serialize(text),
            char character => JsonSerializer.Serialize(character),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString()!
        };
    }
}

using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace WslManager.Tests;

/// <summary>
/// Whether a person gets to everything that the engine can do: Checks --ways "WSL Manager.dll" App.json SCRIPTS ways.txt
/// It follows the built program from its start on, through every method that something really calls, down to the engine. An operation or a fact of the engine that nothing on this way uses is one that no person can reach.
/// So it notices a removed button as well, because the method behind it is then called by nobody. ways.txt holds what the window needs on purpose not to have, each with its reason. A line there that is not true any more is a fault too.
/// </summary>
internal static class Ways
{
    private static readonly Dictionary<int, OpCode> codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(field => (OpCode)field.GetValue(null)!).ToDictionary(code => (ushort)code.Value & 0xffff);

    public static int Run(string app, string words, string scripts, string allowed)
    {
        var reasons = File.ReadAllLines(allowed).Where(line => line.Trim().Length > 0 && line[0] != '#').Select(line => line.Split("  ", 2, StringSplitOptions.TrimEntries)).ToDictionary(line => line[0], line => line.Length > 1 ? line[1] : "");
        var used = new Walk(app).Used;
        var there = Offers();
        var missing = there.Where(one => !used.Contains(one) && !used.Contains(one[..one.LastIndexOf('.')] + ".Deconstruct")).ToHashSet();
        missing.UnionWith(Scripts(scripts, Path.Combine(Path.GetDirectoryName(allowed)!, "../src/Engine")));
        missing.UnionWith(Unnamed(words, Path.Combine(Path.GetDirectoryName(allowed)!, "../src/Engine")));
        int bad = 0;
        bool IsAllowed(string one) => reasons.ContainsKey(one) || reasons.ContainsKey(one.Split('.')[0] + ".*");
        foreach (string one in missing.Where(one => !IsAllowed(one)).Order()) { bad++; Console.WriteLine("NO WAY  " + one); }
        foreach (string one in reasons.Keys.Where(one => one.EndsWith(".*") ? !missing.Any(two => two.StartsWith(one[..^1])) : !missing.Contains(one)).Order()) { bad++; Console.WriteLine("NOT TRUE ANY MORE  " + one); }
        foreach (string one in reasons.Where(one => one.Value.Length < 10).Select(one => one.Key)) { bad++; Console.WriteLine("WITHOUT A REASON  " + one); }
        Console.WriteLine($"{there.Count} operations and facts of the engine, {there.Count(used.Contains)} of them in the window, {reasons.Count} on purpose not. {(bad == 0 ? "Everything has its way." : bad + " faults.")}");
        return bad == 0 ? 0 : 1;
    }

    /// <summary>What the engine offers: each operation, and each fact in what an operation gives back or says on the way. What only its own parts say to each other is not among them.</summary>
    private static SortedSet<string> Offers()
    {
        const BindingFlags own = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var offers = new SortedSet<string>(StringComparer.Ordinal);
        var types = new HashSet<Type>();
        var open = new Queue<Type>();
        void Meet(Type type)
        {
            if (type.HasElementType) { Meet(type.GetElementType()!); return; }
            foreach (var inner in type.GetGenericArguments()) Meet(inner);
            if (type.Assembly == typeof(Engine).Assembly && !type.IsEnum && !type.IsInterface && type != typeof(Engine) && types.Add(type)) open.Enqueue(type);
        }
        foreach (var method in typeof(Engine).GetMethods(own).Where(method => !method.IsSpecialName))
        {
            offers.Add("Engine." + method.Name);
            Meet(method.ReturnType);
            foreach (var parameter in method.GetParameters()) if (typeof(Delegate).IsAssignableFrom(parameter.ParameterType)) Meet(parameter.ParameterType);
        }
        foreach (var told in typeof(Engine).GetEvents(own)) Meet(told.EventHandlerType!);
        while (open.TryDequeue(out var type))
        {
            foreach (var fact in type.GetProperties(own)) { offers.Add(type.Name + "." + fact.Name); Meet(fact.PropertyType); }
            foreach (var told in type.GetEvents(own)) Meet(told.EventHandlerType!);
            foreach (var method in type.GetMethods(own).Where(method => !method.IsSpecialName && method.DeclaringType == type && method.Name is not ("Equals" or "GetHashCode" or "ToString" or "Deconstruct" or "<Clone>$" or "Dispose"))) { offers.Add(type.Name + "." + method.Name); Meet(method.ReturnType); }
        }
        return offers;
    }

    /// <summary>The words that each script understands and the engine never says.</summary>
    private static IEnumerable<string> Scripts(string folder, string engine)
    {
        string source = string.Concat(Directory.GetFiles(engine, "*.cs").Concat(Directory.GetFiles(Path.Combine(engine, "Linux"), "*.sh")).Select(File.ReadAllText));
        foreach (string file in Directory.GetFiles(folder, "*.sh", SearchOption.AllDirectories))
            foreach (Match line in Regex.Matches(File.ReadAllText(file), @"(?m)^\s*((?:-{1,2}[a-z][a-z-]*(?:=[a-z*]*)?\s*\|?\s*)+)\)"))
                foreach (Match word in Regex.Matches(line.Groups[1].Value, @"--[a-z-]+(=[a-z]+)?"))
                    if (!Regex.IsMatch(source, Regex.Escape(word.Value.Split('=')[0]) + "(?![a-z-])")) yield return Path.GetFileNameWithoutExtension(file) + word.Value;
    }

    /// <summary>The tools that the engine knows and nobody named for a person.</summary>
    private static IEnumerable<string> Unnamed(string words, string engine)
    {
        var known = JsonDocument.Parse(File.ReadAllText(words)).RootElement.EnumerateObject().Select(one => one.Name).ToHashSet();
        return Engine.ToolNames.Where(tool => !known.Contains("tools." + tool)).Select(tool => "tool " + tool);
    }

    private sealed class Walk
    {
        public readonly HashSet<string> Used = new(StringComparer.Ordinal);
        private readonly MetadataReader meta;
        private readonly PEReader pe;
        private readonly Queue<MethodDefinitionHandle> open = new();
        private readonly HashSet<MethodDefinitionHandle> seen = [];
        private readonly HashSet<TypeDefinitionHandle> made = [];
        private readonly ILookup<string, (TypeDefinitionHandle Type, MethodDefinitionHandle Method)> named;

        public Walk(string file)
        {
            pe = new PEReader(File.OpenRead(file));
            meta = pe.GetMetadataReader();
            named = meta.MethodDefinitions.ToLookup(method => meta.GetString(meta.GetMethodDefinition(method).Name), method => (meta.GetMethodDefinition(method).GetDeclaringType(), method));
            // It starts where Windows starts it.
            Reach((MethodDefinitionHandle)MetadataTokens.Handle(pe.PEHeaders.CorHeader!.EntryPointTokenOrRelativeVirtualAddress));
            while (open.TryDequeue(out var method)) Read(method);
            if (Environment.GetEnvironmentVariable("WAYS") is { } show) foreach (var one in meta.MethodDefinitions) { var type = meta.GetTypeDefinition(meta.GetMethodDefinition(one).GetDeclaringType()); string full = meta.GetString(type.Name) + "." + meta.GetString(meta.GetMethodDefinition(one).Name); if (full.Contains(show)) Console.WriteLine((seen.Contains(one) ? "seen " : "     ") + full); }
            pe.Dispose();
        }

        private void Reach(MethodDefinitionHandle method)
        {
            if (!seen.Add(method)) return;
            open.Enqueue(method);
            var definition = meta.GetMethodDefinition(method);
            var type = definition.GetDeclaringType();
            string name = meta.GetString(definition.Name);
            Make(type, name == ".ctor");
            // Whoever calls a method that has other forms in other types may get each of them.
            if (definition.Attributes.HasFlag(MethodAttributes.Virtual)) foreach (var other in named[name]) if (other.Type != type && made.Contains(other.Type)) Reach(other.Method);
        }

        /// <summary>A type whose object is made can be asked by Windows and by others through everything that it replaces, and its first use runs its fixed values.</summary>
        private void Make(TypeDefinitionHandle handle, bool isObject)
        {
            var type = meta.GetTypeDefinition(handle);
            foreach (var method in type.GetMethods()) if (meta.GetString(meta.GetMethodDefinition(method).Name) == ".cctor") Reach(method);
            if (!isObject || !made.Add(handle)) return;
            foreach (var method in type.GetMethods())
            {
                var definition = meta.GetMethodDefinition(method);
                if (!definition.Attributes.HasFlag(MethodAttributes.Virtual)) continue;
                // One that only follows an interface of the program counts when somebody asks for it there.
                string name = meta.GetString(definition.Name);
                bool isOwn = type.GetInterfaceImplementations().Select(one => meta.GetInterfaceImplementation(one).Interface).Where(one => one.Kind == HandleKind.TypeDefinition)
                    .Any(one => meta.GetTypeDefinition((TypeDefinitionHandle)one).GetMethods().Any(asked => meta.GetString(meta.GetMethodDefinition(asked).Name) == name && !seen.Contains(asked)));
                if (!isOwn) Reach(method);
            }
        }

        private void Read(MethodDefinitionHandle handle)
        {
            var method = meta.GetMethodDefinition(handle);
            if (method.RelativeVirtualAddress == 0) return;
            var bytes = pe.GetMethodBody(method.RelativeVirtualAddress).GetILReader();
            while (bytes.RemainingBytes > 0)
            {
                int value = bytes.ReadByte();
                if (value == 0xfe) value = 0xfe00 | bytes.ReadByte();
                var code = codes[value];
                switch (code.OperandType)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar: bytes.ReadByte(); break;
                    case OperandType.InlineVar: bytes.ReadInt16(); break;
                    case OperandType.InlineI8 or OperandType.InlineR: bytes.ReadInt64(); break;
                    case OperandType.InlineSwitch: int count = bytes.ReadInt32(); for (int i = 0; i < count; i++) bytes.ReadInt32(); break;
                    case OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineTok or OperandType.InlineType: Follow(MetadataTokens.EntityHandle(bytes.ReadInt32())); break;
                    default: bytes.ReadInt32(); break;
                }
            }
        }

        private void Follow(EntityHandle handle)
        {
            switch (handle.Kind)
            {
                case HandleKind.MethodDefinition: Reach((MethodDefinitionHandle)handle); break;
                case HandleKind.MethodSpecification: Follow(meta.GetMethodSpecification((MethodSpecificationHandle)handle).Method); break;
                case HandleKind.FieldDefinition:
                    // A method that waits becomes a type of its own, and only its fields lead there. Their names hold ">d".
                    var owner = meta.GetFieldDefinition((FieldDefinitionHandle)handle).GetDeclaringType();
                    if (meta.GetString(meta.GetTypeDefinition(owner).Name).Contains(">d")) foreach (var step in meta.GetTypeDefinition(owner).GetMethods()) Reach(step);
                    else Make(owner, false);
                    break;
                case HandleKind.MemberReference:
                    var member = meta.GetMemberReference((MemberReferenceHandle)handle);
                    string name = meta.GetString(member.Name);
                    var parent = member.Parent;
                    if (parent.Kind == HandleKind.TypeSpecification) parent = Plain((TypeSpecificationHandle)parent);
                    if (parent.Kind == HandleKind.TypeReference) Used.Add(meta.GetString(meta.GetTypeReference((TypeReferenceHandle)parent).Name) + "." + name.Replace("get_", ""));
                    else if (parent.Kind == HandleKind.TypeDefinition)
                    {
                        foreach (var own in named[name]) if (own.Type == (TypeDefinitionHandle)parent) Reach(own.Method);
                        if (meta.GetString(meta.GetTypeDefinition((TypeDefinitionHandle)parent).Name).Contains(">d")) foreach (var step in meta.GetTypeDefinition((TypeDefinitionHandle)parent).GetMethods()) Reach(step);
                    }
                    break;
            }
        }

        /// <summary>The type behind one with types of its own, as in List of something.</summary>
        private EntityHandle Plain(TypeSpecificationHandle handle)
        {
            var bytes = meta.GetBlobReader(meta.GetTypeSpecification(handle).Signature);
            if (bytes.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance) return default;
            bytes.ReadByte();
            return bytes.ReadTypeHandle();
        }
    }
}

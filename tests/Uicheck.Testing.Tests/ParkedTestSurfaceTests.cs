using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;

[assembly: CLSCompliant(false)]

namespace Uicheck.Testing.Tests;

public sealed class ParkedTestSurfaceTests
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic
        | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    // The launch options of the browser (the live trace in the run directory): the public override of Playwright's.
    private const string LaunchOptions = "LaunchOptionsAsync";

    // The surface is deliberate: ParkedTest declares exactly what is listed here (the public and the
    // protected members; the private ones are free). A later PR that adds helpers extends this list on
    // purpose; it does not delete the test.
    private static readonly string[] _surface =
    [
        "protected .ctor()",
        "protected abstract string Site { get; }",
        "protected internal Task ActAsync(params string[] args)",
        "protected internal Task ExpectFreshAsync()",
        "protected internal Task FrameAsync(params string[] args)",
        "protected internal Task ExpectGetAsync(string expected, params string[] args)",
        "protected internal Task ExpectNetAsync(string glob, string path, int count, params NetExpect[] expected)",
        "protected internal Task ExpectShotAsync(string address, string baseline, [CallerFilePath] string sourceFile = \"\")",
        "protected internal Task ExpectTreeAsync(string address, string baseline, [CallerFilePath] string sourceFile = \"\")",
        "protected internal Task MarkAsync()",
        "protected internal Task OpenAsync(params string[] args)",
        "protected internal Task PressAsync(params string[] args)",
        "protected internal Task SetAsync(params string[] args)",
        "protected internal Task TabAsync(params string[] args)",
        "public const string SiteVariable",
        "public override BrowserNewContextOptions ContextOptions()",
        "public override Task<BrowserTypeLaunchOptions> LaunchOptionsAsync()",
        "public Task TraceSetUpAsync()",
        "public Task TraceTearDownAsync()",
    ];

    // The set-up and the tear-down of the trace: public, as NUnit calls them, and nothing else is public.
    private static readonly string[] _traceMethods = ["TraceSetUpAsync", "TraceTearDownAsync"];

    [Fact]
    public void ParkedTest_IsAPublicAbstractPageTest()
    {
        Type type = typeof(ParkedTest);

        Assert.True(type.IsPublic);
        Assert.True(type.IsAbstract);
        // By name: this small-tier project must not name a Playwright symbol (R-025).
        Assert.Equal("Microsoft.Playwright.NUnit.PageTest", type.BaseType?.FullName);
    }

    [Fact]
    public void ParkedTest_DeclaresExactlyTheDeliberatePublicAndProtectedMembers()
    {
        string[] members =
        [
            .. typeof(ParkedTest).GetMembers(Declared)
                .Where(m => IsVisible(m) && !IsCompilerGenerated(m))
                .Select(m => Describe(m))
                .Order(StringComparer.Ordinal),
        ];

        Assert.Equal([.. _surface.Order(StringComparer.Ordinal)], members);
    }

    [Fact]
    public void ParkedTest_TheSiteVariableIsUichecksSite()
    {
        FieldInfo field = typeof(ParkedTest).GetField("SiteVariable", Declared)!;

        Assert.True(field.IsLiteral);
        Assert.Equal("UICHECK_SITE", field.GetRawConstantValue());
    }

    [Fact]
    public void ParkedTest_SiteIsAnAbstractProtectedGetterOnly()
    {
        PropertyInfo site = typeof(ParkedTest).GetProperty("Site", Declared)!;

        Assert.Equal(typeof(string), site.PropertyType);
        MethodInfo getter = site.GetMethod!;
        Assert.True(getter.IsAbstract);
        Assert.True(getter.IsFamily);
        Assert.Null(site.SetMethod);
    }

    [Fact]
    public void ParkedTest_TheHelpersAreProtectedAndReturnATask()
    {
        MethodInfo[] helpers =
        [
            .. typeof(ParkedTest).GetMethods(Declared)
                .Where(m => IsVisible(m) && m.Name.EndsWith("Async", StringComparison.Ordinal) && !IsCompilerGenerated(m)
                    && !_traceMethods.Contains(m.Name, StringComparer.Ordinal)
                    && !string.Equals(m.Name, LaunchOptions, StringComparison.Ordinal)),
        ];

        Assert.Equal(12, helpers.Length);
        Assert.All(helpers, m => Assert.True(m.IsFamilyOrAssembly && !m.IsPublic, m.Name));
        Assert.All(helpers, m => Assert.Equal(typeof(Task), m.ReturnType));
    }

    // The launch options: a public instance override without parameters of the virtual of Playwright's BrowserTest,
    // a task of its launch options, with no NUnit attribute (Playwright calls it at the launch). By name: this
    // small-tier project must not name a Playwright symbol.
    [Fact]
    public void ParkedTest_LaunchOptionsAsyncIsThePublicOverrideOfTheBrowserTest()
    {
        MethodInfo method = typeof(ParkedTest).GetMethod(LaunchOptions, Declared)!;

        Assert.NotNull(method);
        Assert.True(method.IsPublic);
        Assert.False(method.IsStatic);
        Assert.True(method.IsVirtual);
        Assert.False(method.IsFinal);
        Assert.Empty(method.GetParameters());
        Assert.Equal("Microsoft.Playwright.NUnit.BrowserTest", method.GetBaseDefinition().DeclaringType?.FullName);
        Assert.Equal(typeof(Task<>), method.ReturnType.GetGenericTypeDefinition());
        Assert.Equal("Microsoft.Playwright.BrowserTypeLaunchOptions", method.ReturnType.GetGenericArguments()[0].FullName);
        Assert.DoesNotContain(
            method.GetCustomAttributes(inherit: false),
            a => a.GetType().FullName!.StartsWith("NUnit.", StringComparison.Ordinal));
    }

    // The trace methods: public instance methods without parameters that return a Task, the set-up carrying NUnit's
    // SetUp attribute and the tear-down its TearDown attribute, neither both. By name: this small-tier project must
    // not name an NUnit or a Playwright symbol.
    [Theory]
    [InlineData("TraceSetUpAsync", "NUnit.Framework.SetUpAttribute", "NUnit.Framework.TearDownAttribute")]
    [InlineData("TraceTearDownAsync", "NUnit.Framework.TearDownAttribute", "NUnit.Framework.SetUpAttribute")]
    public void ParkedTest_TheTraceMethodsArePublicTasksWithTheirNUnitAttribute(string name, string attribute, string other)
    {
        MethodInfo method = typeof(ParkedTest).GetMethod(name, Declared)!;

        Assert.NotNull(method);
        Assert.True(method.IsPublic);
        Assert.False(method.IsStatic);
        Assert.False(method.IsVirtual);
        Assert.Empty(method.GetParameters());
        Assert.Equal(typeof(Task), method.ReturnType);
        string[] attributes = [.. method.GetCustomAttributes(inherit: false).Select(a => a.GetType().FullName!)];
        Assert.Contains(attribute, attributes, StringComparer.Ordinal);
        Assert.DoesNotContain(other, attributes, StringComparer.Ordinal);
    }

    // No other declared method of the type carries a set-up or a tear-down: the trace pair is the whole lifecycle the
    // helper adds.
    [Fact]
    public void ParkedTest_OnlyTheTraceMethodsCarryASetUpOrATearDown()
    {
        string[] lifecycle =
        [
            .. typeof(ParkedTest).GetMethods(Declared)
                .Where(m => m.GetCustomAttributes(inherit: false).Any(a =>
                    a.GetType().FullName is "NUnit.Framework.SetUpAttribute" or "NUnit.Framework.TearDownAttribute"
                        or "NUnit.Framework.OneTimeSetUpAttribute" or "NUnit.Framework.OneTimeTearDownAttribute"))
                .Select(m => m.Name)
                .Order(StringComparer.Ordinal),
        ];

        Assert.Equal(_traceMethods, lifecycle);
    }

    [Fact]
    public void TheAssembly_ExportsOnlyParkedTestAndNetExpect()
    {
        string[] exported =
        [
            .. typeof(ParkedTest).Assembly.GetExportedTypes().Select(t => t.FullName!).Order(StringComparer.Ordinal),
        ];

        Assert.Equal(["Uicheck.Testing.NetExpect", "Uicheck.Testing.ParkedTest"], exported);
    }

    // The access of a member as the attributes of a method give it; null for a member that is not
    // described (the accessors of a property and the other special names are described by their property).
    private static MethodAttributes? AccessOf(MemberInfo member)
    {
        return member switch
        {
            MethodBase { IsSpecialName: true } and not ConstructorInfo => null,
            MethodBase method => method.Attributes & MethodAttributes.MemberAccessMask,
            FieldInfo field => (MethodAttributes)(field.Attributes & FieldAttributes.FieldAccessMask),
            PropertyInfo property => (property.GetMethod ?? property.SetMethod)!.Attributes & MethodAttributes.MemberAccessMask,
            Type { IsNestedPublic: true } => MethodAttributes.Public,
            Type { IsNestedFamily: true } => MethodAttributes.Family,
            Type { IsNestedFamORAssem: true } => MethodAttributes.FamORAssem,
            _ => null,
        };
    }

    private static bool IsVisible(MemberInfo member) =>
        AccessOf(member) is MethodAttributes.Public or MethodAttributes.Family or MethodAttributes.FamORAssem;

    // The closures, the state machines and the lambdas of the compiler: by the attribute or by the name.
    private static bool IsCompilerGenerated(MemberInfo member) =>
        member.Name.StartsWith('<') || member.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false);

    private static string Access(MemberInfo member)
    {
        return AccessOf(member) switch
        {
            MethodAttributes.Public => "public",
            MethodAttributes.Family => "protected",
            _ => "protected internal",
        };
    }

    private static string Describe(MemberInfo member)
    {
        return member switch
        {
            ConstructorInfo constructor => Access(constructor) + " .ctor(" + Parameters(constructor.GetParameters()) + ")",
            MethodInfo method => Access(method) + Modifiers(method) + Name(method.ReturnType) + " " + method.Name + "("
                + Parameters(method.GetParameters()) + ")",
            FieldInfo field => Access(field) + (field.IsLiteral ? " const " : " ") + Name(field.FieldType) + " " + field.Name,
            PropertyInfo property => PropertyText(property),
            _ => member.MemberType + " " + member.Name,
        };
    }

    private static string PropertyText(PropertyInfo property)
    {
        MethodInfo accessor = property.GetMethod ?? property.SetMethod!;
        string getter = property.GetMethod is null ? string.Empty : "get; ";
        string setter = property.SetMethod is null ? string.Empty : "set; ";
        return Access(property) + Modifiers(accessor) + Name(property.PropertyType) + " " + property.Name + " { "
            + getter + setter + "}";
    }

    private static string Modifiers(MethodInfo method)
    {
        if (method.IsAbstract)
        {
            return " abstract ";
        }

        bool overrides = method.IsVirtual && method.GetBaseDefinition().DeclaringType != method.DeclaringType;
        return overrides ? " override " : " ";
    }

    private static string Parameters(ParameterInfo[] parameters) =>
        string.Join(", ", parameters.Select(p => ParameterText(p)));

    private static string ParameterText(ParameterInfo parameter)
    {
        string text = Name(parameter.ParameterType) + " " + parameter.Name;
        if (parameter.IsDefined(typeof(ParamArrayAttribute), inherit: false))
        {
            text = "params " + text;
        }

        if (parameter.IsDefined(typeof(CallerFilePathAttribute), inherit: false))
        {
            text = "[CallerFilePath] " + text;
        }

        return parameter.HasDefaultValue ? text + " = \"" + parameter.DefaultValue + "\"" : text;
    }

    private static string Name(Type type)
    {
        if (type == typeof(void))
        {
            return "void";
        }

        if (type == typeof(string))
        {
            return "string";
        }

        if (type == typeof(int))
        {
            return "int";
        }

        if (type.IsGenericType)
        {
            string name = type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)];
            return name + "<" + string.Join(", ", type.GetGenericArguments().Select(argument => Name(argument))) + ">";
        }

        return type.IsArray ? Name(type.GetElementType()!) + "[]" : type.Name;
    }
}

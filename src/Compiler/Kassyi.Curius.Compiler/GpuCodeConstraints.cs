using Kassyi.Curius.Compiler.Analysis;

namespace Kassyi.Curius.Compiler;

/// <summary>
/// The Curius restrictions on device code, decided in one place: the analyzers report a violation, and the transpiler uses
/// the same answer only to decide whether it can emit the construct.
/// </summary>
/// <remarks>
/// A check written twice drifts; the analyzer and the transpiler then disagree on edge cases (#461). Each member takes
/// the syntax it judges and the semantic model, so that it works on the user's source and on a lowered copy of it.
/// </remarks>
internal static class GpuCodeConstraints
{
    private const string ExpressionTypeMetadataName = "System.Linq.Expressions.Expression";

    /// <summary>
    /// Whether a GPU function returns <see langword="void"/>, an unmanaged type with a device representation, or is a
    /// valid device iterator (CURI0004). A kernel cannot return a ref struct: its launcher returns the result of each
    /// thread in an array.
    /// </summary>
    public static bool HasSupportedReturnType(IMethodSymbol method, ITranspilerDialect dialect) =>
        method.ReturnType.SpecialType == SpecialType.System_Void ||
        IteratorTypeResolver.IsDeviceIteratorMethod(method) ||
        IsSharedMemoryHandleReturn(method) ||
        (method.ReturnType.IsUnmanagedType &&
         !(method.ReturnType.IsRefLikeType && method.HasAttribute(KnownAttributes.GpuKernel)) &&
         (StructLayoutValidator.HasDeviceRepresentation(method.ReturnType, dialect) ||
          IsReportedAsRuntimeOnly(method.ReturnType)));

    // [WHY] A SharedMemory<T> is the pointer to its block's memory on the device, so a device function can hand it on
    // (#1085); a kernel cannot return one to the host
    private static bool IsSharedMemoryHandleReturn(IMethodSymbol method) =>
        method.ReturnType.IsSharedMemoryType() && !method.HasAttribute(KnownAttributes.GpuKernel);

    // [WHY] CURI0003 already reports a runtime-only type (decimal, GCHandle, ...); CURI0004 would repeat it
    private static bool IsReportedAsRuntimeOnly(ITypeSymbol type) => GetRuntimeOnlyTypeName(type) is not null;

    /// <summary>The return type of <paramref name="method"/> as the CURI0004 message names it.</summary>
    public static string FormatReturnType(IMethodSymbol method) =>
#pragma warning disable RS0030 // Message text only (not a hot path); keeps the C# spelling of the type.
        method.ReturnType.ToDisplayString();
#pragma warning restore RS0030

    /// <summary>The CURI0066 reason for an instance device function declared on a class or other reference type.</summary>
    public const string InstanceOnReferenceTypeReason =
        "is declared on a reference type (device code has no class instances; mark the method as 'static')";

    /// <summary>The CURI0066 reason for an instance device function that is a member of an extension block.</summary>
    public const string InstanceInExtensionBlockReason =
        "is an instance member of an extension block (declare a static method with a 'this' parameter in the class " +
        "around the block, or mark a static member of the block)";

    /// <summary>The CURI0066 reason for an instance device function that is not an ordinary method.</summary>
    public const string InstanceNotOrdinaryReason =
        "is not an ordinary method (mark an ordinary static [GpuDeviceFunction] instead)";

    /// <summary>The CURI0066 reason for an instance device function declared on a generic struct.</summary>
    public const string InstanceOnGenericStructReason =
        "is declared on a generic struct (generic struct instance device functions are not supported yet)";

    /// <summary>The CURI0066 reason for an instance device function that reaches a barrier or warp collective.</summary>
    public const string InstanceSuspendingReason =
        "reaches a barrier or warp collective, and the CPU state machine cannot keep the receiver across a barrier (mark the method as 'static')";

    /// <summary>
    /// Why <paramref name="method"/>, an instance <c>[GpuDeviceFunction]</c> method, is not supported in this form, or
    /// <see langword="null"/> when it is a supported non-suspending ordinary method of a non-generic struct (CURI0066).
    /// </summary>
    public static string? GetInstanceDeviceFunctionProblem(IMethodSymbol method, Compilation? compilation)
    {
        if (method.IsStatic || !method.HasAttribute(KnownAttributes.GpuDeviceFunction))
        {
            return null;
        }

        if (ExtensionBlocks.IsExtensionBlock(method.ContainingType))
        {
            return InstanceInExtensionBlockReason;
        }

        if (method.ContainingType is not { IsValueType: true })
        {
            return InstanceOnReferenceTypeReason;
        }

        if (method.MethodKind != MethodKind.Ordinary)
        {
            return InstanceNotOrdinaryReason;
        }

        if (method.ContainingType.IsGenericType)
        {
            return InstanceOnGenericStructReason;
        }

        if (compilation != null && SuspensionAnalysis.IsSuspendingFunction(method, compilation))
        {
            return InstanceSuspendingReason;
        }

        return null;
    }

    /// <summary>
    /// Whether device code cannot hold a value of <paramref name="type"/> because it is a function pointer, which points into
    /// host code (CURI0003).
    /// </summary>
    public static bool IsFunctionPointer(ITypeSymbol? type) => type is IFunctionPointerTypeSymbol;

    /// <summary>
    /// The name of <paramref name="type"/> when only the .NET runtime can give it meaning, so device code cannot use it
    /// (CURI0003): <c>dynamic</c> (dynamic dispatch through the runtime binder), <see cref="TypedReference"/> (a
    /// reference tracked by the GC), <c>GCHandle</c> (a handle of the GC) or <see langword="decimal"/> (arithmetic in
    /// software of the BCL, with no C++ type or literal); otherwise <see langword="null"/>.
    /// </summary>
    public static string? GetRuntimeOnlyTypeName(ITypeSymbol? type) => type switch
    {
        { TypeKind: TypeKind.Dynamic } => "dynamic",
        { SpecialType: SpecialType.System_Decimal } => "decimal",
        { SpecialType: SpecialType.System_TypedReference } => nameof(TypedReference),
        INamedTypeSymbol { Name: TypeConstants.GCHandleType } named when named.ContainingNamespace.IsSystemRuntimeInteropServices() =>
            TypeConstants.GCHandleType,
        _ => null
    };

    /// <summary>Whether <paramref name="type"/> is a delegate type.</summary>
    public static bool IsDelegate(ITypeSymbol? type) => type is { TypeKind: TypeKind.Delegate };

    /// <summary>
    /// Whether <paramref name="node"/> combines delegates (CURI0003): <c>a + b</c> and <c>a - b</c> with a delegate
    /// result (the result type decides: <c>null + f</c> has no type on its left), and <c>a += b</c> and
    /// <c>a -= b</c> on a delegate.
    /// </summary>
    public static bool IsDelegateCombination(SyntaxNode node, SemanticModel model) => node switch
    {
        BinaryExpressionSyntax binary when binary.Kind() is SyntaxKind.AddExpression or SyntaxKind.SubtractExpression =>
            IsDelegate(model.GetTypeSymbol(binary)),
        AssignmentExpressionSyntax assignment
            when assignment.Kind() is SyntaxKind.AddAssignmentExpression or SyntaxKind.SubtractAssignmentExpression =>
            IsDelegate(model.GetTypeSymbol(assignment.Left)),
        _ => false
    };

    /// <summary>
    /// The CURI0003 text for the type <see cref="object"/>, <see cref="Delegate"/> or
    /// <see cref="MulticastDelegate"/>.
    /// </summary>
    public const string HeapObjectType =
        "type object, Delegate or MulticastDelegate (a reference to a heap object, which device code cannot hold)";

    /// <summary>Whether <paramref name="type"/> is <see cref="object"/>, which device code cannot hold (CURI0003).</summary>
    public static bool IsObject(ITypeSymbol? type) => type is { SpecialType: SpecialType.System_Object };

    /// <summary>
    /// Whether <paramref name="type"/> is <see cref="object"/>, <see cref="Delegate"/>,
    /// <see cref="MulticastDelegate"/>, or a one-dimensional array of those types (CURI0003).
    /// </summary>
    public static bool IsHeapObjectType(ITypeSymbol? type) => type switch
    {
        {
            SpecialType:
                SpecialType.System_Object or
                SpecialType.System_Delegate or
                SpecialType.System_MulticastDelegate
        } => true,
        IArrayTypeSymbol { Rank: 1 } array => IsHeapObjectType(array.ElementType),
        _ => false
    };

    /// <summary>Whether <paramref name="type"/> is <see cref="string"/>, which device code cannot hold (CURI0002).</summary>
    public static bool IsString(ITypeSymbol? type) => type is { SpecialType: SpecialType.System_String };

    /// <summary>
    /// Whether device code can create an object of <paramref name="type"/> with <c>new</c>: a struct or a
    /// <c>SharedMemory&lt;T&gt;</c> (CURI0001). A type that does not resolve is the C# compiler's error, not this one.
    /// </summary>
    public static bool IsSupportedObjectCreation(ITypeSymbol? type) =>
        type is null or IErrorTypeSymbol ||
        type.TypeKind is TypeKind.Error or TypeKind.Struct ||
        type.IsSharedMemoryType();

    /// <summary>
    /// The CURI0003 text for a lambda converted to an expression tree, which builds objects of
    /// <c>System.Linq.Expressions</c> on the heap.
    /// </summary>
    public const string ExpressionTreeLambda = "lambda converted to an expression tree (heap allocation)";

    /// <summary>The CURI0003 text for a class in the type arguments of a delegate type.</summary>
    public const string ClassInDelegateType =
        "class type in a delegate type (a class has no device representation)";

    /// <summary>The CURI0003 text for an array of delegates.</summary>
    public const string ArrayOfDelegates =
        "array of delegates (each delegate has a type of its own on the device, so the elements cannot share one)";

    /// <summary>The CURI0003 text for a delegate that is assigned, or merged by ?:, ??, ??= or a switch expression, from anything but static methods.</summary>
    public const string ReassignedDelegate =
        "delegate variable that takes more than one lambda, local function or value (each lambda and local function has a type of its own on the device; only static methods can be reassigned or merged, and ?? and ??= are not supported)";

    /// <summary>The CURI0003 text for f.Invoke, as a method group, of a delegate that may be null.</summary>
    public const string InvokeGroupOfNullableDelegate =
        "Invoke method group of a delegate that may be null (C# throws where the delegate is created, which the device does not)";

    /// <summary>The CURI0003 text for a lambda that returns a lambda.</summary>
    public const string LambdaReturningLambda =
        "lambda that returns a lambda (the inner lambda keeps the variables of the outer one by reference, which no longer exist when the outer one has returned)";

    /// <summary>The CURI0003 text for a delegate local that has no initial value.</summary>
    public const string DelegateWithoutInitialValue =
        "delegate variable without an initial value (its device type is the type of its initializer)";

    /// <summary>The CURI0003 text for a ref or out parameter of a delegate type.</summary>
    public const string ReferenceToDelegate =
        "ref or out delegate parameter (the device type of a delegate is the type of its initializer, which the callee cannot name)";

    /// <summary>The CURI0003 text for the null literal of a delegate type whose result is a delegate.</summary>
    public const string NullDelegateOfDelegateResult =
        "null of a delegate type whose result is a delegate (a delegate on the device has no type to write for it)";

    /// <summary>
    /// Whether <paramref name="lambda"/> is converted to an expression tree (<c>Expression&lt;Func&lt;int&gt;&gt; e =
    /// () =&gt; 1</c>, also <c>LambdaExpression</c> and <c>Expression</c>) rather than a delegate (CURI0003).
    /// </summary>
    public static bool IsExpressionTreeLambda(AnonymousFunctionExpressionSyntax lambda, SemanticModel model)
    {
        if (model.Compilation.GetTypeByMetadataName(ExpressionTypeMetadataName) is not { } expression)
        {
            return false;
        }

        for (var type = model.GetConvertedTypeSymbol(lambda); type is not null; type = type.BaseType)
        {
            if (type.OriginalDefinition.IsEqualTo(expression))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The CURI0003 text for <c>with</c> on a class or record class, which allocates a new object.</summary>
    public const string WithOnReferenceType = "with expression on a reference type (heap allocation)";

    /// <summary>
    /// Why <c>with</c> cannot assign <paramref name="member"/> on the device, or <see langword="null"/> when it can
    /// (CURI0003): a <c>[GpuReadOnly]</c> member is <c>const</c> on the device.
    /// </summary>
    /// <param name="member">The member named on the left of a <c>with</c> initializer assignment.</param>
    public static string? GetWithMemberProblem(ISymbol? member)
    {
        var type = member switch
        {
            IFieldSymbol field => field.Type,
            IPropertySymbol property => property.Type,
            _ => null
        };
        if (member == null || type == null)
        {
            return null;
        }

        // [WHY] A [GpuReadOnly] array member stays assignable: the device holds it as a CuriusArray of const elements
        return member.HasAttribute(KnownAttributes.GpuReadOnly) && !type.TryGetArrayLikeElementType(out _)
            ? $"with expression assigning the [GpuReadOnly] member '{member.Name}'"
            : null;
    }

    /// <summary>
    /// Why device code cannot call the user-defined operator <paramref name="method"/> (CURI0060): the operator name and
    /// the name of the type that declares it, or <see langword="null"/> when the operator has a device definition.
    /// </summary>
    /// <remarks>
    /// [WHY] A closed list, as for calls (<c>CallTargetClassifier</c>): the transpiler writes an operator expression as
    /// the C++ operator, which exists only when the dialect's C++ type defines it, so the namespace of the type proves
    /// nothing (#512). Two operators have a definition: a <c>[GpuOperatorMacro]</c> one, which the transpiler expands
    /// to a call of its target where <see cref="OperatorMacroPosition"/> allows it, and one that a row of the dialect's
    /// YAML names, which declares that the dialect's C++ type defines the C++ operator (no row does today). A
    /// <c>[CudaIntrinsic]</c> or intrinsic pattern also maps a method, but the operator expression would not call it.
    /// </remarks>
    public static (string Operator, string Type)? GetOperatorProblem(IMethodSymbol method, ITranspilerDialect dialect)
    {
        if (method.HasAttribute(KnownAttributes.GpuOperatorMacro) || IsDialectOperator(method, dialect))
        {
            return null;
        }

        return (method.Name, method.ContainingType?.Name ?? string.Empty);
    }

    /// <summary>
    /// The user-defined operator that <paramref name="node"/> (a binary, unary, increment or decrement expression or a
    /// compound assignment, of the model's tree or of a lowered tree mapped to it) calls where the transpiler writes it
    /// as an operator, with the user's expression that calls it; <see langword="null"/> for a built-in operator and for
    /// a comparison with <c>null</c> written as a null test (<see cref="NullRepresentation.GetNullTestOperand"/>).
    /// </summary>
    /// <remarks>
    /// [WHY] A node of a lowered tree is mapped back to the user's source by span, which can name a node of another
    /// kind; only an operation of the node's own kind is its operator.
    /// </remarks>
    public static (IMethodSymbol Method, ExpressionSyntax Written)? GetUserDefinedOperator(ExpressionSyntax node,
        SemanticModel model)
    {
        var operation = model.GetSafeOperation(node);
        if (operation?.Syntax is not ExpressionSyntax written ||
            written.RawKind != node.RawKind ||
            operation.GetUserDefinedOperator() is not { } method ||
            (node is BinaryExpressionSyntax binary && NullRepresentation.GetNullTestOperand(binary, model) != null))
        {
            return null;
        }

        return (method, written);
    }

    private static bool IsDialectOperator(IMethodSymbol method, ITranspilerDialect dialect) =>
        !method.HasAttribute(KnownAttributes.CudaIntrinsic) &&
        method.ContainingType?.HasAttribute(KnownAttributes.CudaIntrinsicPattern) != true &&
        dialect.TryMapIntrinsic(method, out _);

    /// <summary>
    /// The CURI0003 text for a call of a <c>[GpuKernel]</c> method from device code: a kernel is launched by the host
    /// through its launcher, and C++ has no call of it from another kernel or a device function.
    /// </summary>
    public static string FormatKernelCalledFromDeviceCode(IMethodSymbol kernel) =>
        $"call of the [GpuKernel] method '{kernel.Name}' from device code (a kernel runs only through its launcher; " +
        "move its body to a [GpuDeviceFunction] method and call that from both)";

    /// <summary>
    /// The CURI0003 text for a <c>[GpuKernel]</c> method named without a call (<c>Action&lt;int[]&gt; f = K;</c>): a
    /// delegate to a kernel would call it from device code.
    /// </summary>
    public static string FormatKernelNamedInDeviceCode(IMethodSymbol kernel) =>
        $"the [GpuKernel] method '{kernel.Name}' used as a method group in device code (a kernel runs only through " +
        "its launcher; move its body to a [GpuDeviceFunction] method and name that instead)";

    /// <summary>
    /// The CURI0003 text for <c>+</c>, <c>-</c>, <c>+=</c> or <c>-=</c> on delegates, which builds a multicast
    /// delegate: device code has no list of targets that is built at run time, so only a combination whose targets
    /// are known at compile time can run.
    /// </summary>
    public const string DelegateCombination =
        "delegate combination (+, -, +=, -=) is not supported in GPU code, because its targets are not known at " +
        "compile time; call each method in turn";

    /// <summary>The CURI0003 text for a switch expression arm with a <c>when</c> clause.</summary>
    public const string SwitchArmWhenClauseNotSupported = "Switch expression arms with 'when' clauses are not supported";

    /// <summary>The CURI0003 text for a switch expression arm whose pattern is not a constant or a discard.</summary>
    public const string SwitchArmPatternNotSupported =
        "Switch expression patterns other than constant and discard are not supported";

    /// <summary>Whether a switch expression arm's pattern is one the transpiler emits: a constant or a discard (CURI0003).</summary>
    public static bool IsSupportedSwitchArmPattern(PatternSyntax pattern) =>
        pattern is ConstantPatternSyntax or DiscardPatternSyntax;

    /// <summary>
    /// The CURI0003 text for a barrier in the scope of a <c>using</c>: the CPU state machine returns at a barrier, which
    /// would dispose the resource before the code after the barrier uses it.
    /// </summary>
    public const string BarrierInUsingScope = "barrier in the scope of a using";

    /// <summary>
    /// The CURI0003 text for a local that a switch section declares and another section uses, of a type that the C++
    /// cannot declare before the switch and assign later: a span (or another ref struct), a ref local, a stack array, or
    /// a local with a form of its own (shared memory, WMMA fragment, iterator, class).
    /// </summary>
    public const string SwitchSectionLocalNotDeclarable =
        "span, ref local, stack array or other local that needs its initializer, used by another switch section than the one that declares it";

    /// <summary>
    /// The CURI0003 text for a <c>ref</c> local that the CPU state machine would have to keep in its frame and CURI0039
    /// does not report: one rebound with <c>= ref</c>, one used in another state than its declaration (a switch
    /// section), or the <c>ref</c> iteration variable of a <c>foreach</c> used across a barrier. The frame cannot hold
    /// a reference (#921).
    /// </summary>
    public const string RefLocalHeldByCpuStateMachine =
        "ref local that the CPU state machine keeps across a barrier or a call that may suspend " +
        "(rebound with '= ref', used in another switch section, or a ref foreach variable)";

    /// <summary>
    /// The CURI0003 text for <c>default</c> of <c>SharedMemory&lt;T&gt;</c>: the language cannot block it, and shared
    /// memory has no size until it is declared with a count.
    /// </summary>
    public const string SharedMemoryWithoutCount =
        "SharedMemory<T> without an element count (default); declare it with new SharedMemory<T>(count)";

    /// <summary>The CURI0003 text for a <c>SharedMemory&lt;T&gt;</c> local declared without an initializer.</summary>
    public const string SharedMemoryLocalWithoutInitializer =
        "SharedMemory<T> local without an initializer; declare it with new SharedMemory<T>(count)";

    /// <summary>
    /// The CURI0003 text for a struct local whose <c>SharedMemory&lt;T&gt;</c> member no code of the method assigns: the
    /// local is <c>default</c> or <c>new T()</c>, so the member has no size.
    /// </summary>
    public const string SharedMemoryHolderWithoutMemory =
        "struct local with a SharedMemory<T> member that the method never assigns (default or new T()); " +
        "assign the member a SharedMemory<T> declared with new SharedMemory<T>(count)";

    /// <summary>
    /// The CURI0003 text for a call of a generic method that uses <c>default</c> of a type parameter, instantiated with
    /// <c>SharedMemory&lt;T&gt;</c>.
    /// </summary>
    public const string SharedMemoryGenericDefault =
        "generic method that uses default of a type parameter, instantiated with SharedMemory<T> " +
        "(a SharedMemory<T> has no size until it is declared with new SharedMemory<T>(count))";

    /// <summary>The CURI0001 subject for a <c>new</c> expression or an array creation.</summary>
    public const string ObjectCreation = "Object creation ('new')";

    /// <summary>
    /// The CURI0001 subject for a collection expression whose target is a class or an interface: no <c>new</c> is written,
    /// so the message names the target type.
    /// </summary>
    public static string FormatCollectionExpressionTarget(ITypeSymbol? target) =>
#pragma warning disable RS0030 // Message text only (not a hot path); keeps the C# spelling of the type.
        $"A collection expression of type '{target?.ToDisplayString()}' (a class or interface value)";
#pragma warning restore RS0030

    /// <summary>
    /// The CURI0003 text for <c>x is K</c> (a constant <c>K</c>) where the tested value is not a primitive, an enum, a
    /// string or a <c>Nullable&lt;T&gt;</c> of a primitive or an enum, and for the <see langword="null"/> constant on a
    /// string.
    /// </summary>
    public const string ConstantPatternInputNotSupported =
        "constant pattern on a value that is not a primitive, an enum or a string, or a null constant on a string";

    /// <summary>
    /// The CURI0003 text for a store through the pointer of <c>fixed (char* p = "text")</c>: C# changes the interned
    /// string, which the device holds as a read-only constant.
    /// </summary>
    public const string FixedStringWrite =
        "write through the pointer of a fixed statement over a string (the device holds a string as a read-only constant)";

    /// <summary>
    /// The CURI0003 text for a use of the pointer of <c>fixed (char* p = "text")</c> other than reading its characters:
    /// a callee or a later store may write through it, and the device holds a string as a read-only constant.
    /// </summary>
    public const string FixedStringEscape =
        "use of the pointer of a fixed statement over a string other than reading its characters (p[i], *p, a comparison, or a local pointer read from it); the device holds a string as a read-only constant";

    /// <summary>The CURI0003 text for a local function declared <c>extern</c>, which has no body to run on the device.</summary>
    public const string ExternLocalFunction =
        "extern local function (an external call cannot run on the device; declare the function with a body)";

    /// <summary>The CURI0003 text for a stack array whose size is not a constant.</summary>
    public const string DynamicArraySize = "dynamic array size";

    /// <summary>
    /// The CURI0003 text for a constant-size local array that lives across a barrier on the CPU state machine, which
    /// moves the local into a context struct and has no stack array form for it there.
    /// </summary>
    public const string StackArrayAcrossBarrier =
        "a constant-size local array that lives across a barrier on the CPU state machine " +
        "(declare it after the last barrier it lives across, or build with CuriusNativeBarrierModel=Stack)";

    /// <summary>The CURI0003 text for an array of more than one dimension, which has no stack array form.</summary>
    public const string MultidimensionalArray =
        "multidimensional array (GPU memory is flat and linear; C# multi-dimensional arrays have heap headers and cannot be passed to device code. Use a 1D array 'T[]' and calculate the index as 'y * width + x')";

    /// <summary>
    /// The CURI0003 text for an element access with more than one argument on a type that is not a multi-dimensional array
    /// (a user-defined indexer such as <c>this[int i, int j]</c>): C++17 reads the comma inside <c>[]</c> as the comma
    /// operator, so the access would use only the last argument.
    /// </summary>
    public const string MultiArgumentIndexer =
        "indexer with more than one argument (C++ reads the comma inside [] as the comma operator and would use only the last argument; pass the arguments to a [GpuDeviceFunction] method instead)";

    /// <summary>The CURI0003 text for an indexer of a struct that returns a reference (<c>ref int this[int i]</c>).</summary>
    public const string RefReturningIndexer =
        "indexer that returns a reference (the accessor functions of a struct indexer return values; use a [GpuDeviceFunction] method that takes the struct by ref instead)";

    /// <summary>The CURI0003 text for an indexer of a struct that has a <c>params</c> parameter.</summary>
    public const string ParamsIndexer =
        "indexer with a params parameter (a call in the expanded form creates an array)";

    /// <summary>The CURI0003 text for an indexer of a struct that has a <c>ref</c>, <c>in</c> or <c>out</c> parameter.</summary>
    public const string ByReferenceIndexerParameter =
        "indexer with a ref, in or out parameter (the accessor functions of a struct indexer take their arguments by value)";

    /// <summary>
    /// The CURI0003 text for an indexer of a struct whose parameter or result is a reference type other than an array
    /// (<c>string</c>, <c>object</c>, a class).
    /// </summary>
    public const string ReferenceTypeIndexer =
        "indexer with a parameter or a result of a reference type (string, object, a class: a device function cannot take or return one)";

    /// <summary>
    /// The CURI0003 text for an indexer of a struct whose parameter or result is a value type the device has no type for
    /// (<c>decimal</c>, <c>DateTime</c>).
    /// </summary>
    public const string NoDeviceTypeIndexer =
        "indexer with a parameter or a result of a type the device has no representation for (decimal, DateTime: a device function cannot take or return one)";

    /// <summary>The CURI0003 text for an indexer of a struct that another assembly declares.</summary>
    public const string ImportedStructIndexer =
        "indexer of a struct from another assembly (the record of the library does not carry its accessor functions)";

    /// <summary>
    /// The CURI0003 text for an indexer of a struct that lies at an offset its alignment does not divide (a struct field
    /// of a <c>[StructLayout(Pack = n)]</c> struct).
    /// </summary>
    public const string UnalignedStructIndexer =
        "indexer of a struct at an offset its alignment does not divide (a struct field of a [StructLayout(Pack = n)] struct: the accessor would read it with the struct's own alignment, CUDA error 716; copy the struct to a local, use the indexer there and assign the local back)";

    /// <summary>The CURI0003 text for a write to a struct indexer other than a simple assignment statement.</summary>
    public const string StructIndexerWrite =
        "write to a struct indexer other than a simple assignment statement (a compound assignment, an increment or decrement, or an assignment whose value is used)";

    /// <summary>The CURI0003 text for the assignment to a struct indexer whose index and value interfere.</summary>
    public const string StructIndexerInterference =
        "assignment to a struct indexer whose arguments and value read or write the same variable (C++ does not fix their order; assign the index to a local first)";

    /// <summary>
    /// The CURI0003 text for the read of a struct indexer whose arguments interfere with each other and with the receiver.
    /// </summary>
    public const string StructIndexerReceiverInterference =
        "read of a struct indexer whose arguments read or write the same variable as each other and as the receiver (C++ does not fix their order; assign the receiver or an index to a local first)";

    /// <summary>
    /// The CURI0003 text for an array of length zero: C# gives a non-null empty array, which the Curius representation of a
    /// null array (no data) cannot tell apart from null.
    /// </summary>
    public const string ZeroLengthArray = "zero-length array";

    /// <summary>
    /// Whether <paramref name="type"/> is, wraps, or holds (directly or in a nested user struct) a multidimensional array
    /// (<c>T[,]</c>, <c>T[,,]</c>, ...), which device code cannot represent (CURI0003, #613).
    /// </summary>
    public static bool ContainsMultidimensionalArray(ITypeSymbol type)
    {
        using var visits = StructVisits.Start();
        return ContainsMultidimensionalArray(type, visits);
    }

    // [WHY] Each struct is searched once (visits), also a struct that holds itself (CS0523) or arrays of itself
    // several times; a larger construction of a generic struct that names itself stops there
    // (GrowingGenericStructs), so the search ends without a depth bound, which would cut off what lies below a
    // struct first met deep in the tree
    private static bool ContainsMultidimensionalArray(ITypeSymbol type, StructVisits visits)
    {
        var unwrapped = type.UnwrapNullableArrayLike() ?? type;
        if (unwrapped is IArrayTypeSymbol { Rank: > 1 })
        {
            return true;
        }

        if (unwrapped.TryGetArrayLikeElementType(out var elementType))
        {
            return ContainsMultidimensionalArray(elementType, visits);
        }

        if (unwrapped is INamedTypeSymbol { TypeKind: TypeKind.Struct } structType &&
            TypeLayoutCalculator.IsUserStruct(structType) &&
            visits.TryVisit(structType))
        {
            foreach (var member in StructAbiMembers.Get(structType))
            {
                if (ContainsMultidimensionalArray(member.Type, visits))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// The CURI0003 text (<see cref="MultidimensionalArray"/>, <see cref="ZeroLengthArray"/>) for the array that
    /// <paramref name="value"/> creates as the initializer of a local of <paramref name="declaredType"/>, or
    /// <see langword="null"/> when it can be a stack array. A span over an empty <c>stackalloc</c> or collection
    /// expression is not reported: it is an empty span, as in C#.
    /// </summary>
    public static string? GetStackArrayShapeProblem(ExpressionSyntax value, ITypeSymbol? declaredType,
        SemanticModel semanticModel)
    {
        if (declaredType is IArrayTypeSymbol { Rank: > 1 } ||
            value is ArrayCreationExpressionSyntax { Type.RankSpecifiers: [{ Sizes.Count: > 1 }, ..] })
        {
            return MultidimensionalArray;
        }

        if (!InitializationSyntaxExtractor.TryGetArrayInitialization(value, out var count, out var size, out _))
        {
            return null;
        }

        var isEmptyArrayCreation = value is ArrayCreationExpressionSyntax &&
                                   size != null &&
                                   StackArrayLocals.TryGetConstantSize(size, semanticModel, out var length) &&
                                   length == 0;
        var isEmptyArrayInitializer = declaredType is IArrayTypeSymbol && count == 0;
        return isEmptyArrayCreation || isEmptyArrayInitializer ? ZeroLengthArray : null;
    }

    /// <summary>
    /// Whether <paramref name="node"/>, an array creation of a lowered body, is the value that the state machine
    /// assigns to the frame field of a constant-size local array (CURI0003, <see cref="StackArrayAcrossBarrier"/>): the
    /// creation of an array of one dimension that is no longer the initializer of a declaration, which writes a stack
    /// array.
    /// </summary>
    /// <remarks>
    /// The one test of the transpiler, which reports the form where it writes the creation, and of
    /// <see cref="StateMachineOnlyFormFinder.FindAfterLowering"/>, which finds it before. An array of more than one
    /// dimension is <see cref="MultidimensionalArray"/> wherever it is, so it is not this form.
    /// </remarks>
    public static bool IsStackArrayAcrossBarrier(ArrayCreationExpressionSyntax node, SemanticModel semanticModel) =>
        GetStackArrayShapeProblem(node, null, semanticModel) is not MultidimensionalArray &&
        IsContextFieldValue(node);

    // The state machine moves a local that lives across a barrier into its context struct, and its initializer becomes
    // __curius_ctx->name = <initializer>, which is no longer a declaration that writes a stack array
    private static bool IsContextFieldValue(ExpressionSyntax node) =>
        node.Parent is AssignmentExpressionSyntax
        {
            RawKind: (int)SyntaxKind.SimpleAssignmentExpression,
            Left: MemberAccessExpressionSyntax
            {
                RawKind: (int)SyntaxKind.PointerMemberAccessExpression,
                Expression: IdentifierNameSyntax { Identifier.ValueText: CuriusInternalNames.StateMachine.Context }
            }
        } assignment && assignment.Right == node;

    /// <summary>
    /// Whether the size of a stack array is a constant, which a C++ array declaration needs (CURI0003).
    /// </summary>
    public static bool IsConstantArraySize(ExpressionSyntax size, SemanticModel semanticModel) =>
        semanticModel.GetSafeConstantValue(size).HasValue;

    /// <summary>
    /// The size of the stack array that <paramref name="variable"/> declares without an initializer list
    /// (<c>Span&lt;int&gt; s = stackalloc int[n]</c>, <c>int[] a = new int[n]</c>), when it is not a constant (CURI0003).
    /// </summary>
    /// <param name="variable">A declarator of a local declaration or a <c>fixed</c> statement.</param>
    /// <param name="declaredType">The type of the declaration.</param>
    /// <param name="semanticModel">The semantic model of the declaration.</param>
    public static ExpressionSyntax? FindDynamicArraySize(VariableDeclaratorSyntax variable, ITypeSymbol? declaredType,
        SemanticModel semanticModel)
    {
        if (variable.Initializer == null ||
            !InitializationSyntaxExtractor.TryGetArrayElementType(declaredType, out var elementType, out _) ||
            elementType == null ||
            !InitializationSyntaxExtractor.TryGetArrayInitialization(variable.Initializer.Value, out var count,
                out var size, out var initializer))
        {
            return null;
        }

        if (initializer != null && count.HasValue)
        {
            return null;
        }

        return size != null && !IsConstantArraySize(size, semanticModel) ? size : null;
    }

    /// <summary>
    /// Whether <paramref name="dialect"/> emits <c>Gpu.InlinePtx</c>; the others replace the call with a runtime failure
    /// (CURI0054). Kept temporarily until #1052 and #1054 merge; use
    /// <see cref="Dialects.DialectCallSupport.SupportsInlinePtx"/> instead.
    /// </summary>
    // TODO(#581): Remove once #1052 and #1054 merge.
    public static bool SupportsInlinePtx(ITranspilerDialect dialect) =>
        dialect.Capabilities.HasFlag(DialectCapabilities.InlineAssembly);

    /// <summary>
    /// Whether <paramref name="symbol"/> is a static field or property that lives in host memory, which device code cannot
    /// read (CURI0065). Constants, enum members, the members that <paramref name="dialect"/> maps to an intrinsic and the
    /// members of <c>Kassyi.Curius.Core</c> types are not.
    /// </summary>
    public static bool IsHostStaticMember(ISymbol symbol, ITranspilerDialect dialect)
    {
        var isStaticData = symbol switch
        {
            IFieldSymbol field => field is { IsStatic: true, IsConst: false } && field.ContainingType?.TypeKind != TypeKind.Enum,
            IPropertySymbol property => property.IsStatic && SpanWriteClassifier.ClassifyProperty(property) != SpanPropertyKind.Empty,
            _ => false
        };

        return isStaticData &&
               !dialect.TryMapIntrinsic(symbol, out _) &&
               symbol.ContainingType?.ContainingNamespace.IsCoreNamespace() != true;
    }

    /// <summary>
    /// Whether <paramref name="reference"/>, a reference to <paramref name="symbol"/>, reads a host static member
    /// (<see cref="IsHostStaticMember"/>); a reference inside <c>nameof</c> reads nothing (CURI0065).
    /// </summary>
    public static bool IsHostStaticMemberReference(SyntaxNode reference, ISymbol symbol, SemanticModel semanticModel,
        ITranspilerDialect dialect) =>
        IsHostStaticMember(symbol, dialect) && !NameofOperator.Encloses(reference, semanticModel);

    /// <summary>
    /// Whether the argument of <c>Gpu.InlinePtx</c> is text known at compile time: a constant string or an interpolated
    /// string (CURI0006).
    /// </summary>
    public static bool IsInlinePtxText(ExpressionSyntax argument, SemanticModel semanticModel) =>
        argument is InterpolatedStringExpressionSyntax ||
        semanticModel.GetSafeConstantValue(argument) is { HasValue: true, Value: string };

    /// <summary>The factor of <c>Gpu.Hint.Unroll(factor)</c>, when it is a non-negative <see cref="int"/> constant (CURI0016).</summary>
    public static bool TryGetUnrollFactor(ExpressionSyntax factor, SemanticModel semanticModel, out int value) =>
        TryGetMacroConstantInt(factor, semanticModel, out value) && value >= 0;

    /// <summary>
    /// The value of a macro argument that the transpiler expands at compile time (the start and count of
    /// <c>Gpu.ForUnroll</c>), when it is an <see cref="int"/> constant (CURI0012).
    /// </summary>
    public static bool TryGetMacroConstantInt(ExpressionSyntax argument, SemanticModel semanticModel, out int value)
    {
        if (semanticModel.GetSafeConstantValue(argument) is { HasValue: true, Value: int constant })
        {
            value = constant;
            return true;
        }

        value = 0;
        return false;
    }

    /// <summary>
    /// The loop variable of the body of <c>Gpu.ForUnroll</c> or <c>Gpu.GridStrideLoop</c>: <c>i =&gt; ...</c>, or
    /// <c>(ref ctx, i) =&gt; ...</c> for the overload that takes a context (CURI0011).
    /// </summary>
    public static ParameterSyntax? GetMacroLoopParameter(LambdaExpressionSyntax body, bool hasContext) => body switch
    {
        SimpleLambdaExpressionSyntax simpleLambda => simpleLambda.Parameter,
        ParenthesizedLambdaExpressionSyntax parenLambda when hasContext && parenLambda.ParameterList.Parameters.Count == 2 =>
            parenLambda.ParameterList.Parameters[1],
        ParenthesizedLambdaExpressionSyntax parenLambda when !hasContext && parenLambda.ParameterList.Parameters.Count == 1 =>
            parenLambda.ParameterList.Parameters[0],
        _ => null
    };

    /// <summary>The CURI0003 text for a <c>Gpu.SyncGrid(body)</c> call whose argument is not a lambda.</summary>
    public const string SyncGridRequiresLambda = "Gpu.SyncGrid requires a lambda expression argument";

    /// <summary>
    /// The CURI0003 text for a local declared after a <c>return</c> of a <c>Gpu.SyncGrid</c> body that cannot be declared at
    /// the top of the body and assigned later (<see cref="SyncGridBody.IsUnsplittable"/>).
    /// </summary>
    public const string SyncGridUnsplittableDeclaration =
        "ref, scoped, using, pattern or deconstruction local, or shared memory, array or iterator local, declared after a return in a Gpu.SyncGrid body";

    /// <summary>The CURI0003 text for a <c>goto</c> that leaves its statement of a <c>Gpu.SyncGrid</c> body.</summary>
    public const string SyncGridGotoAcrossGaps = "goto out of a statement of a Gpu.SyncGrid body";

    /// <summary>The CURI0003 text for a <c>return</c> with a value in a <c>Gpu.SyncGrid</c> body (C# rejects it as well).</summary>
    public const string SyncGridReturnWithValue = "return with a value in a Gpu.SyncGrid body";

    /// <summary>
    /// The loop that the <c>Gpu.Hint.Unroll</c> statement <paramref name="hint"/> applies to: the next statement of the same
    /// block or switch section (unwrapping any labels), when it is a <c>for</c>, <c>while</c> or <c>do</c> loop (CURI0017).
    /// </summary>
    public static StatementSyntax? GetUnrolledLoop(ExpressionStatementSyntax hint)
    {
        SyntaxList<StatementSyntax> statements;
        switch (hint.Parent)
        {
            case BlockSyntax block:
                statements = block.Statements;
                break;
            case SwitchSectionSyntax switchSection:
                statements = switchSection.Statements;
                break;
            default:
                return null;
        }

        var index = statements.IndexOf(hint);
        if (index < 0 || index + 1 >= statements.Count)
        {
            return null;
        }

        var nextStmt = SkipLabels(statements[index + 1]);
        return nextStmt is ForStatementSyntax or WhileStatementSyntax or DoStatementSyntax ? nextStmt : null;
    }

    /// <summary>The statement behind the labels of <paramref name="statement"/>, or the statement itself.</summary>
    public static StatementSyntax SkipLabels(StatementSyntax statement)
    {
        while (statement is LabeledStatementSyntax labeled)
        {
            statement = labeled.Statement;
        }

        return statement;
    }

    /// <summary>
    /// The body of a <c>Gpu.SyncGrid(body)</c> call, when it is written as the call's one argument and that argument is a
    /// lambda (CURI0003).
    /// </summary>
    public static bool TryGetSyncGridBody(InvocationExpressionSyntax invocation, [NotNullWhen(true)] out LambdaExpressionSyntax? body)
    {
        var args = invocation.ArgumentList.Arguments;
        body = args.Count == 1 ? args[0].Expression as LambdaExpressionSyntax : null;
        return body != null;
    }
}

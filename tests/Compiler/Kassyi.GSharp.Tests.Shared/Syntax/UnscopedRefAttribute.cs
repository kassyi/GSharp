#nullable enable
using System;

#pragma warning disable CS0436 // The compiler assemblies also define this attribute; the source definition wins
namespace System.Diagnostics.CodeAnalysis;

/// <summary>
/// Lets a test struct return a reference to its own field (the compiler assemblies hide the BCL type).
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Parameter, Inherited = false)]
internal sealed class UnscopedRefAttribute : Attribute;

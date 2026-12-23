// The few JetBrains code annotations this project uses, declared here instead of referencing the JetBrains.Annotations
// package. Rider and ReSharper recognize them by full name in any assembly, so declaring them as internal types is a
// supported alternative to the package; they change nothing at runtime. Visual Studio ignores them.
//
// The view locations themselves are in IdeViewLocations.cs.

namespace JetBrains.Annotations;

/// <summary>Where the IDE looks for a controller's views. <c>{0}</c> is the view, <c>{1}</c> the controller.</summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = true)]
internal sealed class AspMvcViewLocationFormatAttribute(string format) : Attribute
{
    public string Format { get; } = format;
}

/// <summary>Where the IDE looks for partial views. <c>{0}</c> is the partial, <c>{1}</c> the controller.</summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = true)]
internal sealed class AspMvcPartialViewLocationFormatAttribute(string format) : Attribute
{
    public string Format { get; } = format;
}

/// <summary>Where the IDE looks for layouts. <c>{0}</c> is the layout, <c>{1}</c> the controller.</summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = true)]
internal sealed class AspMvcMasterLocationFormatAttribute(string format) : Attribute
{
    public string Format { get; } = format;
}

/// <summary>Where the IDE looks for an area's views. <c>{2}</c> is the area.</summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = true)]
internal sealed class AspMvcAreaViewLocationFormatAttribute(string format) : Attribute
{
    public string Format { get; } = format;
}

/// <summary>Where the IDE looks for an area's partial views. <c>{2}</c> is the area.</summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = true)]
internal sealed class AspMvcAreaPartialViewLocationFormatAttribute(string format) : Attribute
{
    public string Format { get; } = format;
}

/// <summary>Where the IDE looks for an area's layouts. <c>{2}</c> is the area.</summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = true)]
internal sealed class AspMvcAreaMasterLocationFormatAttribute(string format) : Attribute
{
    public string Format { get; } = format;
}

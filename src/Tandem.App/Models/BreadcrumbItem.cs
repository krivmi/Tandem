namespace Tandem.Models;

/// <summary>One part of the address bar. BreadcrumbBar shows <see cref="ToString"/>.</summary>
public sealed class BreadcrumbItem(string name, string location)
{
    public string Name { get; } = name;
    public string Location { get; } = location;
    public override string ToString() => Name;
}

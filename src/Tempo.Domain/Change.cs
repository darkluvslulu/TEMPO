namespace Tempo.Domain;

/// <summary>
/// An explicit edit to one property, so "leave it alone" and "set it to null" are different requests.
/// A plain nullable parameter cannot tell those apart, which is how a field quietly disappears on save.
/// </summary>
/// <typeparam name="T">The property type; may itself be nullable.</typeparam>
public readonly struct Change<T>
{
    internal Change(bool hasValue, T value)
    {
        HasValue = hasValue;
        Value = value;
    }

    /// <summary>True when the caller asked for a new value, including an explicit null.</summary>
    public bool HasValue { get; }

    public T Value { get; }
}

/// <summary>Factories for <see cref="Change{T}"/>; kept off the generic type so the API stays analyzer-clean.</summary>
public static class Change
{
    /// <summary>Set the property to <paramref name="value"/>; a null value clears it.</summary>
    public static Change<T> To<T>(T value) => new(true, value);

    /// <summary>No change requested.</summary>
    public static Change<T> None<T>() => default;
}

namespace BakkahHolding.Application.Common;

/// <summary>Raised when an owner tries to deactivate or delete a property that an active booking, installment plan or lease depends on.</summary>
public sealed class PropertyLockedException : InvalidOperationException
{
    public PropertyLockedException(int propertyId)
        : base($"Property {propertyId} is held by an active booking or lease.") => PropertyId = propertyId;

    public int PropertyId { get; }
}

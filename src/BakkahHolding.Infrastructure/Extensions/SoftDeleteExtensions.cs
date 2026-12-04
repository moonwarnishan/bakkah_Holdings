using BakkahHolding.Domain.Common;

namespace BakkahHolding.Infrastructure.Extensions;

public static class SoftDeleteExtensions
{
    /// <summary>
    /// Marks an entity as soft deleted without removing it from the database.
    /// </summary>
    /// <typeparam name="T">Entity type that inherits from BaseEntity</typeparam>
    /// <param name="entity">The entity to soft delete</param>
    /// <param name="deletedBy">Optional: the user ID who performed the deletion</param>
    public static void SoftDelete<T>(this T entity, string? deletedBy = null) where T : BaseEntity
    {
        entity.IsDeleted = true;
        entity.DeletedAt = DateTime.UtcNow;
        entity.DeletedBy = deletedBy;
    }

    /// <summary>
    /// Restores a soft-deleted entity.
    /// </summary>
    /// <typeparam name="T">Entity type that inherits from BaseEntity</typeparam>
    /// <param name="entity">The entity to restore</param>
    public static void Restore<T>(this T entity) where T : BaseEntity
    {
        entity.IsDeleted = false;
        entity.DeletedAt = null;
        entity.DeletedBy = null;
    }
}

using Microsoft.Extensions.Logging;
using Viento.DataAccess.IRepositories.Catalog;
using Viento.Models.Catalog;
using Viento.Models.Common;
using Viento.Services.People;
using Viento.Services.Sellers;

namespace Viento.Services.Catalog;

/// <summary>Admin management of categories, brands and attributes (permission catalog.manage).</summary>
public interface ICatalogAdminService
{
    Task<IReadOnlyList<CategoryResponse>> ListCategoriesAsync(CancellationToken cancellationToken = default);
    Task<Result<CategoryResponse>> SaveCategoryAsync(int? id, SaveCategoryRequest request, long adminId, CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<CategoryAttributeResponse>>> GetCategoryAttributesAsync(int categoryId, CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<CategoryAttributeResponse>>> SetCategoryAttributesAsync(int categoryId, SetCategoryAttributesRequest request, long adminId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BrandResponse>> ListBrandsAsync(string? search, CancellationToken cancellationToken = default);
    Task<Result<BrandResponse>> SaveBrandAsync(int? id, SaveBrandRequest request, long adminId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AttributeResponse>> ListAttributesAsync(CancellationToken cancellationToken = default);
    Task<Result<AttributeResponse>> SaveAttributeAsync(int? id, SaveAttributeRequest request, long adminId, CancellationToken cancellationToken = default);
    Task<Result<AttributeResponse>> SaveAttributeValueAsync(int attributeId, int? valueId, SaveAttributeValueRequest request, long adminId,
        CancellationToken cancellationToken = default);
}

internal sealed class CatalogAdminService(ICatalogMasterRepository repository, ICategoryCache categories, ILogger<CatalogAdminService> logger)
    : ICatalogAdminService
{
    private static readonly HashSet<string> IconKeys =
    [
        "shirt", "sparkles", "baby", "gem", "heart-pulse", "house", "cooking-pot", "wrench", "smartphone", "footprints", "dumbbell",
        "gift", "book", "car", "paw", "shopping-bag",
    ];

    public async Task<IReadOnlyList<CategoryResponse>> ListCategoriesAsync(CancellationToken cancellationToken = default) =>
        (await categories.GetAsync(includeInactive: true, cancellationToken)).Select(c => CatalogMapper.ToCategory(c, admin: true)).ToList();

    public async Task<Result<CategoryResponse>> SaveCategoryAsync(int? id, SaveCategoryRequest request, long adminId, CancellationToken cancellationToken = default)
    {
        var slug = SellerFormats.Slugify(string.IsNullOrWhiteSpace(request.Slug) ? request.Name : request.Slug);
        if (slug.Length < 2) return Error.Validation("Catalog.InvalidSlug", "Enter a link for the category (letters and numbers).");
        if (request.ParentId == id && id is not null) return Error.Validation("Catalog.InvalidParent", "A category cannot be its own parent.");
        var iconKey = string.IsNullOrWhiteSpace(request.IconKey) ? null : request.IconKey.Trim().ToLowerInvariant();
        if (iconKey is not null && !IconKeys.Contains(iconKey)) return Error.Validation("Catalog.InvalidIcon", "Choose one of the listed icons.");

        var savedId = await repository.SaveCategoryAsync(new CategoryWrite(
            id, request.ParentId, request.Name.Trim(), slug, request.Description?.Trim(), iconKey, request.ImageUrl?.Trim(),
            request.Colour?.Trim().ToLowerInvariant(), request.SortOrder, request.IsActive, request.CommissionPercent,
            request.DefaultHsnCode?.Trim(), request.DefaultGstRate, RowVersion.Decode(request.RowVersion)), adminId, cancellationToken);

        categories.Invalidate();
        logger.LogInformation("Admin {AdminId} saved category {CategoryId} ({Slug}).", adminId, savedId, slug);

        var saved = (await categories.GetAsync(includeInactive: true, cancellationToken)).FirstOrDefault(c => c.Id == savedId);
        return saved is null ? Error.NotFound("Catalog.CategoryNotFound", "Category not found.") : CatalogMapper.ToCategory(saved, admin: true);
    }

    public async Task<Result<IReadOnlyList<CategoryAttributeResponse>>> GetCategoryAttributesAsync(int categoryId, CancellationToken cancellationToken = default) =>
        Result.Success(CatalogMapper.ToCategoryAttributes(await repository.GetCategoryAttributesAsync(categoryId, cancellationToken)));

    public async Task<Result<IReadOnlyList<CategoryAttributeResponse>>> SetCategoryAttributesAsync(int categoryId, SetCategoryAttributesRequest request,
        long adminId, CancellationToken cancellationToken = default)
    {
        var ids = request.Attributes.Select(a => a.AttributeId).ToList();
        if (ids.Count != ids.Distinct().Count()) return Error.Validation("Catalog.DuplicateAttribute", "Each attribute can be added once.");

        await repository.SetCategoryAttributesAsync(categoryId, ids, request.Attributes.Where(a => a.IsRequired).Select(a => a.AttributeId).ToList(),
            adminId, cancellationToken);
        logger.LogInformation("Admin {AdminId} set {Count} attributes on category {CategoryId}.", adminId, ids.Count, categoryId);
        return await GetCategoryAttributesAsync(categoryId, cancellationToken);
    }

    public async Task<IReadOnlyList<BrandResponse>> ListBrandsAsync(string? search, CancellationToken cancellationToken = default) =>
        (await repository.ListBrandsAsync(includeInactive: true, search, cancellationToken)).Select(b => CatalogMapper.ToBrand(b, admin: true)).ToList();

    public async Task<Result<BrandResponse>> SaveBrandAsync(int? id, SaveBrandRequest request, long adminId, CancellationToken cancellationToken = default)
    {
        var slug = SellerFormats.Slugify(string.IsNullOrWhiteSpace(request.Slug) ? request.Name : request.Slug);
        if (slug.Length < 2) return Error.Validation("Catalog.InvalidSlug", "Enter a link for the brand (letters and numbers).");

        var savedId = await repository.SaveBrandAsync(new BrandWrite(id, request.Name.Trim(), slug, request.LogoUrl?.Trim(), request.IsActive,
            RowVersion.Decode(request.RowVersion)), adminId, cancellationToken);
        var saved = (await repository.ListBrandsAsync(includeInactive: true, null, cancellationToken)).FirstOrDefault(b => b.Id == savedId);
        return saved is null ? Error.NotFound("Catalog.BrandNotFound", "Brand not found.") : CatalogMapper.ToBrand(saved, admin: true);
    }

    public async Task<IReadOnlyList<AttributeResponse>> ListAttributesAsync(CancellationToken cancellationToken = default) =>
        CatalogMapper.ToAttributes(await repository.ListAttributesAsync(includeInactive: true, cancellationToken), admin: true);

    public async Task<Result<AttributeResponse>> SaveAttributeAsync(int? id, SaveAttributeRequest request, long adminId, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(request.InputType)) return Error.Validation("Catalog.InvalidInputType", "Choose text or colour.");
        var code = SellerFormats.Slugify(string.IsNullOrWhiteSpace(request.Code) ? request.Name : request.Code);
        if (code.Length < 2) return Error.Validation("Catalog.InvalidAttributeCode", "Enter a code for the attribute (letters and numbers).");

        var savedId = await repository.SaveAttributeAsync(new AttributeWrite(id, code, request.Name.Trim(), request.InputType, request.IsVariantAxis,
            request.IsFilterable, request.SortOrder, request.IsActive, RowVersion.Decode(request.RowVersion)), adminId, cancellationToken);
        return await FindAttributeAsync(savedId, cancellationToken);
    }

    public async Task<Result<AttributeResponse>> SaveAttributeValueAsync(int attributeId, int? valueId, SaveAttributeValueRequest request, long adminId,
        CancellationToken cancellationToken = default)
    {
        var slug = SellerFormats.Slugify(string.IsNullOrWhiteSpace(request.Slug) ? request.Value : request.Slug);
        if (slug.Length < 1) return Error.Validation("Catalog.InvalidSlug", "Enter a value made of letters or numbers.");

        await repository.SaveAttributeValueAsync(new AttributeValueWrite(valueId, attributeId, request.Value.Trim(), slug,
            request.ColourHex?.Trim().ToLowerInvariant(), request.SortOrder, request.IsActive), adminId, cancellationToken);
        return await FindAttributeAsync(attributeId, cancellationToken);
    }

    private async Task<Result<AttributeResponse>> FindAttributeAsync(int attributeId, CancellationToken cancellationToken)
    {
        var all = CatalogMapper.ToAttributes(await repository.ListAttributesAsync(includeInactive: true, cancellationToken), admin: true);
        var attribute = all.FirstOrDefault(a => a.Id == attributeId);
        return attribute is null ? Error.NotFound("Catalog.AttributeNotFound", "Attribute not found.") : attribute;
    }
}

using AutoMapper;
using AutoMapper.QueryableExtensions;
using MahantInv.Web.Infrastructure.Data;
using MahantInv.Web.Infrastructure.Dtos.Product;
using MahantInv.Web.Infrastructure.Entities;
using MahantInv.Web.Infrastructure.Interfaces;
using MahantInv.Web.Infrastructure.Utility;
using MahantInv.Web.Infrastructure.ViewModels;
using MahantInv.Web.Service;
using MahantInv.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using static MahantInv.Web.Infrastructure.Utility.Meta;

using MahantInv.Web.Infrastructure.Authorization;
using MahantInv.Web.Infrastructure.Utility;

namespace MahantInv.Web.Api
{
    [Authorize]
    public class ProductApiController : BaseApiController
    {
        private readonly ILogger<ProductApiController> _logger;
        private readonly IProductsRepository _productRepository;
        private readonly IStorageRepository _storageRepository;
        private readonly ICategoryRepository _categoryRepository;
        private readonly IUnitOfWork _unitOfWork;
        private readonly MIDbContext _context;
        private readonly IInventoryService _inventoryService;
        // Allowed image MIME types for validation
        private static readonly string[] AllowedImageMimeTypes = new[]
        {
        "image/jpeg",
        "image/png",
        "image/gif",
        "image/bmp",
        "image/svg+xml"
        };
        public ProductApiController(MIDbContext context, IUnitOfWork unitOfWork, IStorageRepository storageRepository, IMapper mapper, ILogger<ProductApiController> logger, IProductsRepository productRepository, ICategoryRepository categoryRepository, IInventoryService inventoryService) : base(mapper)
        {
            _inventoryService = inventoryService;
            _logger = logger;
            _productRepository = productRepository;
            _storageRepository = storageRepository;
            _categoryRepository = categoryRepository;
            _unitOfWork = unitOfWork;
            _context = context;
        }
        [HasPermission(Permissions.Product.View, Permissions.Sell.View, Permissions.Sell.Add, Permissions.Purchase.View)]
        [HttpGet("product/search")]
        public async Task<IEnumerable<ProductSearchDto>> ProductSearch()
        {
            return await _context.Products.Where(p => p.Enabled).ProjectTo<ProductSearchDto>(_mapper.ConfigurationProvider).ToListAsync();
        }

        /// <summary>Current stock of one product, read fresh when it is picked on Sell / Quick Sell.</summary>
        [HasPermission(Permissions.Product.View, Permissions.Sell.View, Permissions.Sell.Add, Permissions.Purchase.View)]
        [HttpGet("product/{productId:int}/stock")]
        public async Task<IActionResult> ProductStock(int productId)
        {
            var product = await _context.Products.AsNoTracking()
                .Where(p => p.Id == productId)
                .Select(p => new
                {
                    p.Id,
                    p.UnitTypeCode,
                    p.ReorderLevel,
                    // No inventory row yet means nothing has been bought: 0 in stock
                    CurrentStock = _context.ProductInventories.Where(i => i.ProductId == p.Id).Select(i => (double?)i.Quantity).FirstOrDefault() ?? 0
                })
                .FirstOrDefaultAsync();
            if (product == null) return NotFound(new { success = false, errors = new[] { "Product not found" } });
            return Ok(new { success = true, product.Id, product.CurrentStock, product.UnitTypeCode, product.ReorderLevel });
        }

        /// <summary>
        /// Changelog of one product, newest first: field edits, storage/category changes and stock movements,
        /// with what was saved together in one row.
        /// </summary>
        [HasPermission(Permissions.Product.View)]
        [HttpGet("product/{productId:int}/changelog")]
        public async Task<IActionResult> ProductChangelog(int productId, [FromServices] IProductChangelogService changelog)
        {
            var product = await _context.Products.AsNoTracking().Where(p => p.Id == productId)
                .Select(p => new { p.Id, p.Name, p.GujaratiName }).FirstOrDefaultAsync();
            if (product == null) return NotFound(new { success = false, errors = new[] { "Product not found" } });
            var entries = await changelog.GetAsync(productId);
            return Ok(new
            {
                success = true,
                product,
                // History of field changes starts when the audit log was introduced; stock history goes further back
                auditSince = await _context.AuditLogs.MinAsync(a => (DateTime?)a.Timestamp) is DateTime since ? DateTime.SpecifyKind(since, DateTimeKind.Utc) : (DateTime?)null,
                entries = entries.Select(e => new { e.Timestamp, e.User, e.Kind, e.Note, e.Changes })
            });
        }

        [HasPermission(Permissions.Product.View)]
        [HttpGet("products")]
        public async Task<object> GetAllProducats()
        {
            try
            {
                IEnumerable<ProductVM> data = await _productRepository.GetProducts();
                return Ok(data);
            }
            catch (Exception e)
            {
                string GUID = Guid.NewGuid().ToString();
                _logger.LogError(e, GUID, null);
                return BadRequest(new { success = false, errors = new[] { "Unexpected Error " + GUID } });
            }
        }
        [HasPermission(Permissions.Product.Add, Permissions.Product.Edit)]
        [HttpPost("product/save")]
        public async Task<object> SaveProduct([FromBody] ProductCreateDto input)
        {
            var denied = CheckAddOrEdit(input.Id == 0, Permissions.Product.Add, Permissions.Product.Edit);
            if (denied != null) return denied;
            try
            {
                if (!ModelState.IsValid)
                {
                    List<ModelErrorCollection> errors = ModelState.Select(x => x.Value.Errors)
                          .Where(y => y.Count > 0)
                          .ToList();
                    return BadRequest(errors);
                }
                if (string.IsNullOrWhiteSpace(input.StorageNames))
                {
                    return BadRequest(new { success = false, errors = new[] { "Storage field is required" } });
                }
                if (!input.Size.HasValue)
                {
                    return BadRequest(new { success = false, errors = new[] { "Size field is required" } });
                }

                Product? product;
                if (input.Id == 0)
                {
                    product = _mapper.Map<Product>(input);
                    product.Enabled = true;
                }
                else
                {
                    product = await _context.Products
                        .Include(p => p.ProductStorages)
                        .Include(p => p.ProductCategories).ThenInclude(pc => pc.Category)
                        .SingleOrDefaultAsync(p => p.Id == input.Id);
                    if (product == null)
                    {
                        return BadRequest(new { success = false, errors = new[] { "Product not found" } });
                    }
                    product = _mapper.Map<ProductCreateDto, Product>(input, product);
                }
                product.ModifiedAt = DateTime.UtcNow;
                product.LastModifiedById = User.FindFirst(ClaimTypes.NameIdentifier).Value;

                if (input.Id != 0)
                {
                    product.ProductStorages.RemoveAll(p => true);
                }
                var storages = await _context.Storages.ToListAsync();
                product.ProductStorages = new();

                string[] storageNames = input.StorageNames.Split(",");
                foreach (string storageName in storageNames)
                {
                    Storage storage = storages.SingleOrDefault(s => s.Name == storageName);
                    if (storage == null)
                    {
                        product.ProductStorages.Add(new ProductStorage
                        {
                            Storage = new Storage { Name = storageName, Enabled = true }
                        });
                    }
                    else
                    {
                        product.ProductStorages.Add(new ProductStorage
                        {
                            ProductId = product.Id,
                            StorageId = storage.Id
                        });
                        storage.Enabled = true;
                        _context.Storages.Update(storage);
                    }
                }

                // Categories are optional; null means the client didn't send them, so keep what's there
                if (input.CategoryNames != null)
                {
                    await _categoryRepository.SyncProductCategories(product, input.CategoryNames);
                }

                if (input.Id == 0)
                {
                    await _context.AddAsync(product);
                }

                await _context.SaveChangesAsync();

                ProductVM productVM = await _productRepository.GetProductById(product.Id);

                await InlineEdit(new InlineEditDto
                {
                    Id = product.Id,
                    Field = "currentStock",
                    NewValue = input.Stock.ToString()
                });
                return Ok(new { success = true, data = productVM });
            }
            catch (Exception e)
            {
                string GUID = Guid.NewGuid().ToString();
                _logger.LogError(e, GUID, null);
                return BadRequest(new { success = false, errors = new[] { "Unexpected Error " + GUID } });
            }
        }
        [HasPermission(Permissions.Product.View)]
        [HttpGet("product/byid/{productId}")]
        public async Task<object> ProductGetById(int productId)
        {
            try
            {
                ProductVM product = await _productRepository.GetProductById(productId);
                return Ok(product);
            }
            catch (Exception e)
            {
                string GUID = Guid.NewGuid().ToString();
                _logger.LogError(e, GUID, null);
                return BadRequest(new { success = false, errors = new[] { "Unexpected Error " + GUID } });
            }
        }
        [HasPermission(Permissions.Product.Edit)]
        [HttpPost("product/image")]
        public async Task<IActionResult> ChangeProductImage(ChangeProductImageRequest request)
        {
            if (request.File == null || request.File.Length == 0)
            {
                return BadRequest(new { success = false, message = "No file uploaded." });
            }
            // Validate the MIME type of the uploaded file
            if (!IsImageFile(request.File))
            {
                return BadRequest(new { success = false, message = "Only image files are allowed." });
            }
            // Optionally, check the file extension if needed
            string extension = Path.GetExtension(request.File.FileName).ToLower();
            if (!IsValidImageExtension(extension))
            {
                return BadRequest(new { success = false, message = "Invalid image file extension." });
            }
            const long maxFileSize = 2 * 1024 * 1024; // 2 MB
            if (request.File.Length > maxFileSize)
            {
                return BadRequest(new { success = false, message = "File size exceeds 2 MB." });
            }
            Product product = await _context.Products.FindAsync(request.Id);
            if (product == null)
            {
                return BadRequest(new { success = false, message = "Product not found" });
            }

            // Save file to a specific location
            var uploadsFolder = Path.Combine("wwwroot", "ProductImages");
            if (!Directory.Exists(uploadsFolder))
            {
                Directory.CreateDirectory(uploadsFolder);
            }
            // Create a relative path for the file
            var relativeFilePath = Path.Combine(uploadsFolder, $"{product.Id}_{Guid.NewGuid():N}{Path.GetExtension(request.File.FileName)}");

            // Save the file to the relative path
            var absoluteFilePath = Path.Combine(Directory.GetCurrentDirectory(), relativeFilePath);
            using (var stream = new FileStream(absoluteFilePath, FileMode.Create))
            {
                await request.File.CopyToAsync(stream);
            }
            product.PicturePath = $"{relativeFilePath}".Replace("wwwroot", string.Empty);
            _context.Products.Update(product);
            await _context.SaveChangesAsync();

            ProductVM productVM = await _productRepository.GetProductById(product.Id);
            return Ok(new { success = true, data = productVM });
        }
        // Check if the file is a valid image based on MIME type
        private bool IsImageFile(IFormFile file)
        {
            // Check if the MIME type starts with "image/"
            return file.ContentType.StartsWith("image/");
        }

        // Optionally validate file extension to ensure it's an image
        private bool IsValidImageExtension(string extension)
        {
            string[] allowedExtensions = { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".svg" };
            return allowedExtensions.Contains(extension);
        }
        // Delete Product
        [HasPermission(Permissions.Product.Delete)]
        [HttpDelete("product/delete/{productId}")]
        public async Task<object> DeleteProduct(int productId)
        {
            try
            {
                Product product = await _context.Products.FindAsync(productId);
                if (product == null)
                {
                    return BadRequest(new { success = false, errors = new[] { "Product not found" } });
                }
                product.Enabled = false;
                _context.Products.Update(product);
                await _context.SaveChangesAsync();
                return Ok(new { success = true, data = "Product deleted successfully" });
            }
            catch (Exception e)
            {
                string GUID = Guid.NewGuid().ToString();
                _logger.LogError(e, GUID, null);
                return BadRequest(new { success = false, errors = new[] { "Unexpected Error " + GUID } });
            }
        }

        [HasPermission(Permissions.Product.Edit)]
        [HttpPost("product/inlineedit")]
        public async Task<IActionResult> InlineEdit([FromBody] InlineEditDto request)
        {
            var product = await _context.Products.FindAsync(request.Id);
            if (product == null)
            {
                return BadRequest(new { success = false, message = "Product not found." });
            }
            switch (request.Field)
            {
                case "name":
                    request.NewValue = request.NewValue?.Trim();
                    if (string.IsNullOrWhiteSpace(request.NewValue))
                    {
                        return BadRequest(new { success = false, message = "Name cannot be empty." });
                    }
                    product.Name = request.NewValue;
                    break;
                case "gujaratiName":
                    request.NewValue = request.NewValue?.Trim();
                    //if (string.IsNullOrWhiteSpace(request.NewValue))
                    //{
                    //    return BadRequest(new { success = false, message = "Gujarati Name cannot be empty." });
                    //}
                    product.GujaratiName = request.NewValue;
                    break;
                case "company":
                    request.NewValue = request.NewValue?.Trim();
                    product.Company = request.NewValue;
                    break;
                case "description":
                    request.NewValue = request.NewValue?.Trim();
                    product.Description = request.NewValue;
                    break;
                case "orderBulkName":
                    request.NewValue = request.NewValue?.Trim();
                    product.OrderBulkName = request.NewValue;
                    break;
                case "orderBulkQuantity":
                    request.NewValue = request.NewValue?.Trim();
                    if (request.NewValue.IsNullOrWhiteSpace())
                    {
                        product.OrderBulkQuantity = null;
                        break;
                    }
                    if (!int.TryParse(request.NewValue, out int orderBulkQuantity) || orderBulkQuantity < 0)
                    {
                        return BadRequest(new { success = false, message = "Order Bulk Quantity must be a non-negative integer." });
                    }
                    product.OrderBulkQuantity = orderBulkQuantity;
                    break;
                case "currentStock":
                    request.NewValue = request.NewValue?.Trim();
                    if (request.NewValue.IsNullOrWhiteSpace())
                    {
                        return BadRequest(new { success = false, message = "Current Stock is required." });
                    }
                    if (!int.TryParse(request.NewValue, out int currentStock) || currentStock < 0)
                    {
                        return BadRequest(new { success = false, message = "Current Stock must be a non-negative integer." });
                    }
                    // The grid opens the Adjust Stock dialog instead; kept for API callers
                    await _inventoryService.SetStockAsync(product.Id, currentStock, InventoryApiController.NewAdjustRefNo(),
                        StockAdjustReasons.CountCorrection, User.FindFirst(ClaimTypes.NameIdentifier).Value);
                    break;
                case "reorderLevel":
                    request.NewValue = request.NewValue?.Trim();
                    if (request.NewValue.IsNullOrWhiteSpace())
                    {
                        product.ReorderLevel = null;
                        break;
                    }
                    if (!decimal.TryParse(request.NewValue, out decimal reorderLevel) || reorderLevel < 0)
                    {
                        return BadRequest(new { success = false, message = "Reorder Level must be a non-negative number." });
                    }
                    product.ReorderLevel = reorderLevel;
                    break;
                case "disposable":
                    request.NewValue = request.NewValue?.Trim();
                    if (!bool.TryParse(request.NewValue, out bool disposable))
                    {
                        return BadRequest(new { success = false, message = "Disposable must be true or false." });
                    }
                    product.IsDisposable = disposable;
                    break;
                case "storage":
                    request.NewValue = request.NewValue?.Trim();
                    var ps = await _context.ProductStorages.Where(ps => ps.ProductId == product.Id).ToListAsync();
                    _context.ProductStorages.RemoveRange(ps);

                    if (!string.IsNullOrWhiteSpace(request.NewValue))
                    {
                        var storages = request.NewValue.Split(",").Select(s => s.Trim()).Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
                        var dbStorages = await _context.Storages.Where(s => storages.Contains(s.Name)).ToListAsync();
                        foreach (var storage in storages)
                        {
                            _context.ProductStorages.Add(new ProductStorage
                            {
                                ProductId = product.Id,
                                Storage = dbStorages.FirstOrDefault(s => s.Name == storage) ?? new Storage { Name = storage, Enabled = true }
                            });
                        }
                    }
                    break;
                case "category":
                    // Comma-separated names; same rules as the product form (reuse existing, create missing, drop the rest)
                    await _context.Entry(product).Collection(p => p.ProductCategories)
                        .Query().Include(pc => pc.Category).LoadAsync();
                    var categoryNames = (request.NewValue ?? string.Empty).Split(",");
                    await _categoryRepository.SyncProductCategories(product, categoryNames);
                    product.ModifiedAt = DateTime.UtcNow;
                    product.LastModifiedById = User.FindFirst(ClaimTypes.NameIdentifier).Value;
                    await _context.SaveChangesAsync();

                    // Send back the normalized list (trimmed, de-duplicated, sorted) so the grid shows what was stored
                    var savedNames = product.ProductCategories.Select(pc => pc.Category.Name).OrderBy(n => n).ToList();
                    return Ok(new
                    {
                        success = true,
                        message = "Success.",
                        value = savedNames.Count > 0 ? string.Join(", ", savedNames) : null
                    });
                default:
                    return BadRequest(new { success = false, message = "Invalid field." });
            }

            _context.Products.Update(product);
            await _context.SaveChangesAsync();
            return Ok(new { success = true, message = "Success." });
        }
    }

}

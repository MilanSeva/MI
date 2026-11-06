using MahantInv.Web.Infrastructure.Dtos;
using MahantInv.Web.Infrastructure.Entities;
using MahantInv.Web.Infrastructure.Interfaces;
using MahantInv.Web.Infrastructure.Utility;
using MahantInv.Web.Infrastructure.ViewModels;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace MahantInv.Web.Infrastructure.Data
{
    public class ProductInventoryRepository : EfRepository<ProductInventory>, IProductInventoryRepository
    {
        private readonly IProductsRepository _productRepository;
        private readonly IAsyncRepository<Notification> _notificationRepository;
        private readonly IEmailService _emailService;
        public ProductInventoryRepository(IEmailService emailService, IAsyncRepository<Notification> notificationRepository, IProductsRepository productRepository, MIDbContext context) : base(context)
        {
            _productRepository = productRepository;
            _notificationRepository = notificationRepository;
            _emailService = emailService;
        }

        public Task<ProductInventory> GetByProductId(int productId)
        {
            return _context.ProductInventories.SingleOrDefaultAsync(pi => pi.ProductId == productId);
        }

        public async Task<IEnumerable<NotificationViewDTO>> GetNotificationByStatus(List<string> status)
        {
            return await _context.Notifications
                .Where(n => status.Contains(n.Status))
                .OrderByDescending(n => n.CreatedAt)
                .Select(n => new NotificationViewDTO
                {
                    Id = n.Id,
                    Title = n.Title,
                    Message = n.Message,
                    Status = n.Status,
                    ModifiedAt = n.ModifiedAt,
                    CreatedAt = n.CreatedAt,
                    Quantity = n.Quantity
                })
                .OrderByDescending(n => n.CreatedAt)
                .Take(200)
                .ToListAsync();
        }

        /// <summary>
        /// Permanently deletes every notification (any status) created before the start of the given date.
        /// </summary>
        public Task<int> DeleteNotificationsBefore(DateTime date)
        {
            DateTime cutoff = date.Date;
            return _context.Notifications
                .Where(n => n.CreatedAt < cutoff)
                .ExecuteDeleteAsync();
        }

        public async Task IFStockLowGenerateNotification(int productId)
        {
            ProductInventory productInventory = await GetByProductId(productId);

            Product product = await _productRepository.GetByIdAsync(productId);
            if (product.ReorderLevel.HasValue)
            {
                if ((decimal)productInventory.Quantity < product.ReorderLevel.Value)
                {
                    Email email = new()
                    {
                        Subject = new StringBuilder("Low Stock")
                        ,
                        Body = new StringBuilder($@"{product.Name}, {product.UnitTypeCode}, {product.Size}.
                            Reorder Level:{product.ReorderLevel}. Current Stock:{productInventory.Quantity}")
                        ,
                        IsBodyHtml = true
                    };
                    Notification notification = new()
                    {
                        Status = Meta.NotificationStatusTypes.Pending,
                        CreatedAt = Meta.Now,
                        ModifiedAt = Meta.Now,
                        Title = email.Subject.ToString(),
                        Message = email.Body.ToString(),
                        Quantity = productInventory.Quantity
                    };
                    try
                    {
                        await _emailService.SendEmailAsync(email);
                    }
                    catch (Exception)
                    {
                        //Log Error
                    }
                    await _notificationRepository.AddAsync(notification);
                }
            }
        }
    }
}

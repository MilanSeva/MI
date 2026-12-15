using AutoMapper;
using MahantInv.Web.Infrastructure.Authorization;
using MahantInv.Web.Infrastructure.Interfaces;
using MahantInv.Web.Infrastructure.Utility;
using MahantInv.Web.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using static MahantInv.Web.Infrastructure.Utility.Meta;

namespace MahantInv.Web.Controllers
{
    /// <summary>
    /// A sample MVC controller that uses views.
    /// Razor Pages provides a better way to manage view-based content, since the behavior, viewmodel, and view are all in one place,
    /// rather than spread between 3 different folders in your Web project. Look in /Pages to see examples.
    /// See: https://ardalis.com/aspnet-core-razor-pages-%E2%80%93-worth-checking-out/
    /// </summary>
    public class HomeController : BaseController
    {
        private readonly ILogger<HomeController> _logger;
        private readonly IProductUsageRepository _productUsageRepository;

        public HomeController(ILogger<HomeController> logger, IProductUsageRepository productUsageRepository, IMapper mapper) : base(mapper)
        {
            _logger = logger;
            _productUsageRepository = productUsageRepository;
        }
        [Authorize]
        public IActionResult Index()
        {
            if (!User.HasPermission(Permissions.Dashboard.View))
            {
                // Send the user to the first page they may open; with none, the view shows a greeting only
                var landing = User.GetLandingUrl();
                if (landing != null && landing != "/") return LocalRedirect(landing);
            }
            return View();
        }
        [HasPermission(Permissions.Sell.View)]
        public async Task<IActionResult> Sell()
        {
            try
            {
                var buyers = await _productUsageRepository.ListAllAsync();
                ViewBag.Buyers = new SelectList(buyers.Where(b => !string.IsNullOrWhiteSpace(b.Buyer)).Select(b => new { Buyer = b.Buyer }).Distinct(), "Buyer", "Buyer");
                return View();
            }
            catch (Exception e)
            {
                string GUID = Guid.NewGuid().ToString();
                _logger.LogError(e, GUID, null);
                return BadRequest("Unexpected Error " + GUID);
            }
        }
        [HasPermission(Permissions.Sell.Add)]
        public IActionResult QuickSell()
        {
            return View();
        }
        public IActionResult Error()
        {
            return View();
        }
        /// <summary>
        /// The role drop-downs on the Users page. Value and Text are set explicitly: a SelectList over plain
        /// strings renders every option as value="", so the page would send an empty role.
        /// </summary>
        public static SelectList RoleOptions() => new(
            new[] { Roles.Admin, Roles.User, Roles.ProductView, Roles.SellView }
                .Select(r => new SelectListItem { Text = r, Value = r }),
            nameof(SelectListItem.Value), nameof(SelectListItem.Text));

        [Authorize(Roles = Roles.Admin)]
        public IActionResult Users()
        {
            ViewBag.Roles = RoleOptions();
            return View();
        }
    }
}

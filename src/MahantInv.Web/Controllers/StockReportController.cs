using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using static MahantInv.Web.Infrastructure.Utility.Meta;

namespace MahantInv.Web.Controllers
{
    /// <summary>Usage, slow-moving and reorder reports. Data comes from InventoryApiController (api/reports/*).</summary>
    [Authorize(Roles = Roles.Admin + "," + Roles.User)]
    public class StockReportController : Controller
    {
        public IActionResult Index() => View();
    }
}

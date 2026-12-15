using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using static MahantInv.Web.Infrastructure.Utility.Meta;

using MahantInv.Web.Infrastructure.Authorization;
using MahantInv.Web.Infrastructure.Utility;

namespace MahantInv.Web.Controllers
{
    /// <summary>Usage, slow-moving and reorder reports. Data comes from InventoryApiController (api/reports/*).</summary>
    [HasPermission(Permissions.Reports.View)]
    public class StockReportController : Controller
    {
        public IActionResult Index() => View();
    }
}

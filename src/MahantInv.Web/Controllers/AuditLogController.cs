using MahantInv.Web.Infrastructure.Authorization;
using MahantInv.Web.Infrastructure.Utility;
using Microsoft.AspNetCore.Mvc;

namespace MahantInv.Web.Controllers
{
    /// <summary>The Audit Log page. Data comes from AuditLogApiController (api/auditlogs).</summary>
    [HasPermission(Permissions.AuditLog.View)]
    public class AuditLogController : Controller
    {
        public IActionResult Index() => View();
    }
}

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MahantInv.Web.Controllers
{
    [Authorize]
    public class MetaDataController : Controller
    {
        public IActionResult UnitType()
        {
            return View();
        }
        public IActionResult Storage()
        {
            return View();
        }
    }
}

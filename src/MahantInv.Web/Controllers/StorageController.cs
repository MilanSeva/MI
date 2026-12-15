using AutoMapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using static MahantInv.Web.Infrastructure.Utility.Meta;

using MahantInv.Web.Infrastructure.Authorization;
using MahantInv.Web.Infrastructure.Utility;

namespace MahantInv.Web.Controllers
{
    [HasPermission(Permissions.Storage.View)]
    public class StorageController : BaseController
    {
        public StorageController(IMapper mapper) : base(mapper)
        {
        }

        public IActionResult Index()
        {
            return View();
        }

    }
}

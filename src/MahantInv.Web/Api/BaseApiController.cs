using AutoMapper;
using MahantInv.Web.Infrastructure.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace MahantInv.Web.Api
{
    /// <summary>
    /// If your API controllers will use a consistent route convention and the [ApiController] attribute (they should)
    /// then it's a good idea to define and use a common base controller class like this one.
    /// </summary>
    [Route("api")]
    [ApiController]
    public abstract class BaseApiController : ControllerBase
    {
        protected readonly IMapper _mapper;
        public BaseApiController(IMapper mapper)
        {
            _mapper = mapper;
        }

        /// <summary>
        /// For save endpoints that both create and update: null when the user may go ahead
        /// (Add permission for a new record, Edit for an existing one), otherwise a 403 response.
        /// </summary>
        protected IActionResult CheckAddOrEdit(bool isNew, string addPermission, string editPermission)
        {
            if (User.HasPermission(isNew ? addPermission : editPermission)) return null;
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errors = new[] { isNew ? "You do not have permission to add this." : "You do not have permission to edit this." }
            });
        }
    }
}

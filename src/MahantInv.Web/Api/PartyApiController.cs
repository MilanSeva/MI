using AutoMapper;
using MahantInv.Web.Infrastructure.Entities;
using MahantInv.Web.Infrastructure.Interfaces;
using MahantInv.Web.Infrastructure.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using static MahantInv.Web.Infrastructure.Utility.Meta;

using MahantInv.Web.Infrastructure.Authorization;
using MahantInv.Web.Infrastructure.Utility;

namespace MahantInv.Web.Api
{
    [Authorize]
    public class PartyApiController : BaseApiController
    {
        private readonly ILogger<PartyApiController> _logger;
        private readonly IPartiesRepository _partiesRepository;
        public PartyApiController(IMapper mapper, IPartiesRepository partiesRepository, ILogger<PartyApiController> logger) : base(mapper)
        {
            _partiesRepository = partiesRepository;
            _logger = logger;
        }
        [HasPermission(Permissions.Party.View, Permissions.Purchase.View)]
        [HttpGet("parties")]
        public async Task<object> GetAllParties()
        {
            try
            {
                IEnumerable<PartyVM> data = await _partiesRepository.GetParties();
                return Ok(data);
            }
            catch (Exception e)
            {
                string GUID = Guid.NewGuid().ToString();
                _logger.LogError(e, GUID, null);
                return BadRequest(new { success = false, errors = new[] { "Unexpected Error " + GUID } });
            }
        }

        [HasPermission(Permissions.Party.Add, Permissions.Party.Edit)]
        [HttpPost("party/save")]
        public async Task<object> SavePayer([FromBody] Party party)
        {
            var denied = CheckAddOrEdit(party == null || party.Id == 0, Permissions.Party.Add, Permissions.Party.Edit);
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
                party.Country = string.IsNullOrEmpty(party.Country) ? "India" : party.Country;
                party.LastModifiedById = User.FindFirst(ClaimTypes.NameIdentifier).Value;
                party.ModifiedAt = DateTime.UtcNow;
                if (party.Id == 0)
                {
                    await _partiesRepository.AddAsync(party);
                }
                else
                {
                    await _partiesRepository.UpdateAsync(party);
                }
                PartyVM payerVM = await _partiesRepository.GetPartyById(party.Id);
                return Ok(new { success = true, data = payerVM });
            }
            catch (Exception e)
            {
                string GUID = Guid.NewGuid().ToString();
                _logger.LogError(e, GUID, null);
                return BadRequest(new { success = false, errors = new[] { "Unexpected Error " + GUID } });
            }
        }

        [HasPermission(Permissions.Party.View)]
        [HttpGet("party/byid/{partyId}")]
        public async Task<object> PartyGetById(int partyId)
        {
            try
            {
                Party payer = await _partiesRepository.GetByIdAsync(partyId);
                return Ok(payer);
            }
            catch (Exception e)
            {
                string GUID = Guid.NewGuid().ToString();
                _logger.LogError(e, GUID, null);
                return BadRequest(new { success = false, errors = new[] { "Unexpected Error " + GUID } });
            }
        }
    }
}

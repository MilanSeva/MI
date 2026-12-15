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
using System.Threading.Tasks;
using static MahantInv.Web.Infrastructure.Utility.Meta;

using MahantInv.Web.Infrastructure.Authorization;
using MahantInv.Web.Infrastructure.Utility;

namespace MahantInv.Web.Api
{
    [Authorize]
    public class StorageApiController : BaseApiController
    {
        private readonly ILogger<StorageApiController> _logger;
        private readonly IStorageRepository _storageRepository;

        public StorageApiController(IMapper mapper, IStorageRepository storageRepository, ILogger<StorageApiController> logger) : base(mapper)
        {
            _storageRepository = storageRepository;
            _logger = logger;
        }

        [HasPermission(Permissions.Storage.View, Permissions.Product.View)]
        [HttpGet("storages")]
        public async Task<object> GetAllStorages()
        {
            try
            {
                IEnumerable<StorageVM> data = await _storageRepository.GetStorages();
                return Ok(data);
            }
            catch (Exception e)
            {
                string GUID = Guid.NewGuid().ToString();
                _logger.LogError(e, GUID, null);
                return BadRequest("Unexpected Error " + GUID);
            }
        }

        [HasPermission(Permissions.Storage.Add, Permissions.Storage.Edit)]
        [HttpPost("storage/save")]
        public async Task<object> SaveStorage([FromBody] Storage storage)
        {
            var denied = CheckAddOrEdit(storage == null || storage.Id == 0, Permissions.Storage.Add, Permissions.Storage.Edit);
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

                if (storage.Id == 0)
                {
                    storage.Enabled = true;
                    await _storageRepository.AddAsync(storage);
                }
                else
                {
                    storage.Enabled = true;
                    await _storageRepository.UpdateAsync(storage);
                }
                StorageVM storageVM = await _storageRepository.GetStorageById(storage.Id);
                return Ok(new { success = true, data = storageVM });
            }
            catch (Exception e)
            {
                string GUID = Guid.NewGuid().ToString();
                _logger.LogError(e, GUID, null);
                return BadRequest("Unexpected Error " + GUID);
            }
        }

        [HasPermission(Permissions.Storage.View)]
        [HttpGet("storage/byid/{StorageId}")]
        public async Task<object> StorageGetById(int StorageId)
        {
            try
            {
                Storage Storage = await _storageRepository.GetByIdAsync(StorageId);
                return Ok(Storage);
            }
            catch (Exception e)
            {
                string GUID = Guid.NewGuid().ToString();
                _logger.LogError(e, GUID, null);
                return BadRequest("Unexpected Error " + GUID);
            }
        }

    }
}

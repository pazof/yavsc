using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;
using Yavsc.Models;
using Yavsc.Models.Billing;
using Yavsc.Models.Blog;
using Yavsc.Server.Helpers;

namespace Yavsc.Controllers
{
    [Authorize]
    [Produces("application/json")]
    [Route(Constants.APIPrefix + "/estimate"), Authorize]
    public class EstimateApiController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly ILogger _logger;
        public EstimateApiController(ApplicationDbContext context, ILoggerFactory loggerFactory)
        {
            _context = context;
            _logger = loggerFactory.CreateLogger<EstimateApiController>();
        }
        bool UserIsAdminOrThis(string uid)
        {
            if (User.IsInRole(Constants.AdminName)) return true;
            return uid == User.GetUserId();
        }
        bool UserIsAdminOrInThese(string oid, string uid)
        {
            if (User.IsInRole(Constants.AdminName)) return true;
            var cuid = User.GetUserId();
            return cuid == uid || cuid == oid;
        }
        // GET: api/Estimate{?ownerId=User.GetUserId()}
        [HttpGet]
        public IActionResult GetEstimates(string? ownerId = null)
        {
            if (ownerId == null) ownerId = User.GetUserId();
            else if (!UserIsAdminOrThis(ownerId)) // throw new Exception("Not authorized") ;
                                                  // or just do nothing
                return new StatusCodeResult(StatusCodes.Status403Forbidden);
            return Ok(_context.Estimates.Include(e => e.Bill).Include(e => e.Signatures).Where(e => e.OwnerId == ownerId));
        }
        // GET: api/Estimate/5
        [HttpGet("{id}", Name = "GetEstimate")]
        public IActionResult GetEstimate([FromRoute] long id)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            Estimate estimate = _context.Estimates.Include(e => e.Bill).Include(e => e.Signatures).Single(m => m.Id == id);

            if (estimate == null)
            {
                return NotFound();
            }

            if (UserIsAdminOrInThese(estimate.ClientId, estimate.OwnerId))
                return Ok(estimate);
            return new StatusCodeResult(StatusCodes.Status403Forbidden);
        }

        // PUT: api/Estimate/5
        [HttpPut("{id}"), Produces("application/json")]
        public async Task<IActionResult> PutEstimate(long id, [FromBody] Estimate estimate)
        {

            if (!ModelState.IsValid)
            {
                return new BadRequestObjectResult(ModelState);
            }

            if (id != estimate.Id)
            {
                return BadRequest();
            }
            var uid = User.GetUserId();
            if (!User.IsInRole(Constants.AdminName))
            {
                if (uid != estimate.OwnerId)
                {
                    ModelState.AddModelError("OwnerId", "You can only modify your own estimates");
                    return BadRequest(ModelState);
                }
            }

            if (!await CanIssueEstimatesAsync(estimate.OwnerId))
            {
                return Conflict(new { Error = "A business registration is required to issue or edit estimates." });
            }

            var entry = _context.Attach(estimate);
            try
            {
                _context.SaveChanges(User.GetUserId());
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!EstimateExists(id))
                {
                    return NotFound();
                }
                else
                {
                    throw;
                }
            }

            return Ok(new { estimate.Id });
        }

        // POST: api/Estimate
        [HttpPost, Produces("application/json")]
        public async Task<IActionResult> PostEstimate([FromBody] Estimate estimate)
        {
            var uid = User.GetUserId();
            if (estimate.OwnerId == null) estimate.OwnerId = uid;

            if (!User.IsInRole(Constants.AdminName))
            {
                if (uid != estimate.OwnerId)
                {
                    ModelState.AddModelError("OwnerId", "You can only create your own estimates");
                    return BadRequest(ModelState);
                }
            }

            if (!await CanIssueEstimatesAsync(estimate.OwnerId))
            {
                return Conflict(new { Error = "A business registration is required to issue estimates." });
            }

            if (estimate.CommandId != null)
            {
                var query = _context.NominativeServiceCommands
                    .FirstOrDefault(q => q.Id == estimate.CommandId);
                if (query == null)
                {
                    return BadRequest(ModelState);
                }
                query.ValidationDate = DateTime.UtcNow;
                _context.SaveChanges(User.GetUserId());
                _context.Entry(query).State = EntityState.Detached;
            }
            if (!ModelState.IsValid)
            {
                _logger.LogError(JsonConvert.SerializeObject(ModelState));
                return Json(ModelState);
            }
            _context.Estimates.Add(estimate);


            /* _context.AttachRange(estimate.Bill);
             _context.Attach(estimate);
             _context.Entry(estimate).State = EntityState.Added;
             foreach (var line in estimate.Bill)
                 _context.Entry(line).State = EntityState.Added;
             // foreach (var l in estimate.Bill) _context.Attach<CommandLine>(l);
            */
            try
            {
                _context.SaveChanges(User.GetUserId());
            }
            catch (DbUpdateException)
            {
                if (EstimateExists(estimate.Id))
                {
                    return new StatusCodeResult(StatusCodes.Status409Conflict);
                }
                else
                {
                    throw;
                }
            }
            return Ok(new { estimate.Id, estimate.Bill });
        }

        // DELETE: api/Estimate/5
        [HttpDelete("{id}")]
        public IActionResult DeleteEstimate(long id)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            Estimate estimate = _context.Estimates.Include(e => e.Bill).Single(m => m.Id == id);

            if (estimate == null)
            {
                return NotFound();
            }
            var uid = User.GetUserId();
            if (!User.IsInRole(Constants.AdminName))
            {
                if (uid != estimate.OwnerId)
                {
                    ModelState.AddModelError("OwnerId", "You can only create your own estimates");
                    return BadRequest(ModelState);
                }
            }
            if (_context.NominativeServiceCommands.Any(command => command.InvoiceEstimateId == id))
                return Conflict(new { Error = "An invoiced estimate cannot be deleted." });
            _context.Estimates.Remove(estimate);
            _context.SaveChanges(User.GetUserId());

            return Ok(estimate);
        }

        // GET: api/estimate/asclient
        // Ongoing estimates (not yet validated by the client) where the
        // current user is the client who initiated the request.
        // An estimate only becomes visible to the client once the provider
        // has actually established and submitted it (ProviderValidationDate);
        // a freshly inserted request the provider hasn't worked on yet is
        // not something the client can validate, so it's excluded.
        [HttpGet("asclient")]
        public IActionResult GetOngoingEstimatesAsClient()
        {
            var uid = User.GetUserId();
            return Ok(_context.Estimates.Include(e => e.Bill).Include(e => e.Signatures)
                .Where(e => e.ClientId == uid
                    && e.ProviderValidationDate != default
                    && e.ClientValidationDate == default));
        }

        // GET: api/estimate/asprovider
        // Estimates awaiting the provider's signature, established by the
        // current user as the provider. Once the provider validates
        // (ProviderValidationDate stamped), the estimate leaves this list
        // and appears in the client's "awaiting client signature" list.
        [HttpGet("asprovider")]
        public IActionResult GetOngoingEstimatesAsProvider()
        {
            var uid = User.GetUserId();
            return Ok(_context.Estimates.Include(e => e.Bill).Include(e => e.Signatures)
                .Where(e => e.OwnerId == uid && e.ProviderValidationDate == default));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _context.Dispose();
            }
            base.Dispose(disposing);
        }

        // GET: api/v1/estimate/{id}/attachments
        //
        // Liste les chemins de l'espace perso du fournisseur rattachés au
        // devis. Les octets restent servis par /files/{login}/{path}.
        [HttpGet("{id}/attachments")]
        public IActionResult GetAttachments(long id)
        {
            var estimate = _context.Estimates.FirstOrDefault(e => e.Id == id);
            if (estimate == null) return NotFound();
            if (!UserIsAdminOrInThese(estimate.ClientId, estimate.OwnerId))
                return new StatusCodeResult(StatusCodes.Status403Forbidden);

            var ownerName = _context.Users
                .Where(u => u.Id == estimate.OwnerId)
                .Select(u => u.UserName)
                .FirstOrDefault();
            var attached = (estimate.AttachedFiles ?? new List<string>())
                .Select(path => new
                {
                    path,
                    size = 0L,
                    contentType = (string?)null,
                    ownerId = estimate.OwnerId,
                    ownerName
                })
                .ToList();
            return Ok(attached);
        }

        // POST: api/v1/estimate/{id}/attachments   { path }
        //
        // Attache un fichier de l'espace perso du fournisseur au devis, par
        // son chemin relatif. Réservé au fournisseur.
        [HttpPost("{id}/attachments")]
        public IActionResult AttachFile(long id, [FromBody] AttachFileRequest body)
        {
            if (!ModelState.IsValid) return BadRequest(ModelState);
            var estimate = _context.Estimates.FirstOrDefault(e => e.Id == id);
            if (estimate == null) return NotFound();

            var uid = User.GetUserId();
            if (!User.IsInRole(Constants.AdminName) && uid != estimate.OwnerId)
                return new StatusCodeResult(StatusCodes.Status403Forbidden);

            var path = body?.Path?.Trim();
            if (string.IsNullOrWhiteSpace(path) || !path.IsValidYavscPath())
                return BadRequest(new { error = "path required" });

            estimate.AttachedFiles ??= new List<string>();
            if (!estimate.AttachedFiles.Contains(path, StringComparer.Ordinal))
                estimate.AttachedFiles.Add(path);
            _context.SaveChanges(User.GetUserId());
            return Ok(new { estimateId = id, path });
        }

        // DELETE: api/v1/estimate/{id}/attachments   { path }
        //
        // Détache un fichier du devis. Réservé au fournisseur.
        [HttpDelete("{id}/attachments")]
        public IActionResult DetachFile(long id, [FromBody] AttachFileRequest body)
        {
            var estimate = _context.Estimates.FirstOrDefault(e => e.Id == id);
            if (estimate == null) return NotFound();

            var uid = User.GetUserId();
            if (!User.IsInRole(Constants.AdminName) && uid != estimate.OwnerId)
                return new StatusCodeResult(StatusCodes.Status403Forbidden);

            var path = body?.Path?.Trim();
            if (string.IsNullOrWhiteSpace(path) || estimate.AttachedFiles is null
                || !estimate.AttachedFiles.Remove(path))
                return NotFound();
            _context.SaveChanges(User.GetUserId());
            return Ok(new { estimateId = id, path });
        }

        private bool EstimateExists(long id)
        {
            return _context.Estimates.Count(e => e.Id == id) > 0;
        }

        private Task<bool> CanIssueEstimatesAsync(string? performerId)
        {
            if (string.IsNullOrWhiteSpace(performerId))
            {
                return Task.FromResult(false);
            }

            return _context.Performers
                .AsNoTracking()
                .AnyAsync(profile => profile.PerformerId == performerId
                    && profile.SIREN != null
                    && profile.SIREN.Trim() != "");
        }
    }
}

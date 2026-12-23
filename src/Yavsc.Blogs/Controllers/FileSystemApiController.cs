
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using static Yavsc.Constants;

namespace Yavsc.Blogs.Controllers
{
    using Yavsc.Attributes.Validation;
    using Yavsc.Models;
    using Yavsc.Models.Billing;
    using Yavsc.Exceptions;
    using Yavsc.Server.Helpers;
    using Yavsc.Abstract.Helpers;
    using Yavsc.Server.Models.FileSystem;
    using Yavsc.ViewModels.UserFiles;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Options;

    [Authorize,Route(APIPrefix + "/fs")]
    public partial class FileSystemApiController : Controller
    {
        readonly ApplicationDbContext dbContext;
        private readonly IAuthorizationService AuthorizationService;
        private readonly ILogger _logger;
        private readonly SiteSettings siteSettings;

        public FileSystemApiController(ApplicationDbContext context,
        IAuthorizationService authorizationService,
        ILoggerFactory loggerFactory,
        IOptions<SiteSettings> siteSettings)

        {
            AuthorizationService = authorizationService;
            dbContext = context;
            _logger = loggerFactory.CreateLogger<FileSystemApiController>();
            this.siteSettings = siteSettings.Value;
        }

        // GET: api/v1/fs
        [HttpGet()]
        public IActionResult Get()
        {
            return GetDir(null);
        }

        // GET: api/v1/fs/{subdir}
        // Liste les fichiers du sous-répertoire personnel de l'utilisateur.
        [HttpGet("{*subdir}")]
        public IActionResult GetDir([ValidRemoteUserFilePath] string subdir="")
        {
            if (!ModelState.IsValid) return new BadRequestObjectResult(ModelState);
            var uid = User.GetUserId();
            // The personal-storage tree is keyed by the user's login
            // (UserName): EnsureDestinationDirectory writes under
            // {Blog}/{UserName}, the download endpoint and avatar paths
            // use user.UserName too. GetUserId() returns the "sub" claim
            // (a GUID in production), so passing uid here made the listing
            // look under {Blog}/{sub-GUID} — an empty tree, hence the
            // "Mes fichiers" page listing nothing. Resolve the login and
            // list under it.
            var user = dbContext.Users.SingleOrDefault(u => u.Id == uid);
            if (user == null) return NotFound();
            var files = FileSystemHelpers.GetUserFiles(siteSettings, user.UserName, subdir);
            return Ok(files);
        }

        // Chemin relatif à la racine de l'espace perso de l'utilisateur.
        static string RelPath(string subdir, string fileName)
        {
            // Normalize with '/' for cross-platform consistency in DB.
            if (string.IsNullOrWhiteSpace(subdir)) return fileName;
            return $"{subdir.TrimStart('/')}/{fileName}";
        }

        static string StoragePath(string relativePath)
        {
            var root = Path.GetPathRoot(Path.GetFullPath("."))!;
            return "personal/" + Path.GetRelativePath(root,
                Path.GetFullPath(Path.Combine(root, relativePath.TrimStart('/', '\\')))).Replace('\\', '/');
        }

        [HttpPost("{*subdir}")]
        public async Task<IActionResult> Post([FromServices] IResourceUsageService usage,
            [ValidRemoteUserFilePath] string subdir="", CancellationToken cancellationToken = default)
        {
            if (!ModelState.IsValid) return new BadRequestObjectResult(ModelState);
            var uid = User.GetUserId();
            var form = await Request.ReadFormAsync(cancellationToken);
            var anticipatedBytes = 0L;
            foreach (var file in form.Files)
            {
                var path = StoragePath(RelPath(subdir, AbstractFileSystemHelpers.FilterFileName(file.FileName)));
                var previous = await dbContext.ResourceStorageRecords.AsNoTracking()
                    .Where(r => r.UserId == uid && r.Path == path)
                    .Select(r => r.Bytes).SingleOrDefaultAsync(cancellationToken);
                anticipatedBytes = checked(anticipatedBytes + Math.Max(0L, file.Length - previous));
            }
            if (!await usage.TryAdmitAsync(uid, User.Identity?.Name ?? uid, 0m, 0m,
                anticipatedBytes, cancellationToken))
            {
                _logger.LogWarning("Resource quota refused file storage for user {UserId}", uid);
                await ResourceUsageTelemetryMiddleware.WriteQuotaProblemAsync(HttpContext);
                return new EmptyResult();
            }
            string destDir = null;
            List<FileReceivedInfo> received = new List<FileReceivedInfo>();
            InvalidPathException pathex = null;
            try {
                destDir = User.EnsureDestinationDirectory(subdir, siteSettings);
            } catch (InvalidPathException ex) {
                pathex = ex;
            }
            if (pathex!=null)
            {
                _logger.LogError($"invalid sub path: '{subdir}'.");
                return BadRequest(pathex);
            }
            _logger.LogInformation($"Receiving files, saved in '{destDir}' (specified as '{subdir}').");

            var user = dbContext.Users.Single(
                u => u.Id == uid
            );
            int i=0;
            _logger.LogInformation($"Receiving {form.Files.Count} files.");

            foreach (var f in form.Files)
            {
                var path = Path.Combine(destDir, AbstractFileSystemHelpers.FilterFileName(f.FileName));
                var oldLength = System.IO.File.Exists(path) ? new FileInfo(path).Length : 0L;
                var item = user.ReceiveUserFile(destDir, f);
                if (!item.QuotaOffense)
                {
                    item.Length = f.Length;
                    item.ContentType = f.ContentType;
                }

                var newLength = System.IO.File.Exists(path) ? new FileInfo(path).Length : 0L;
                if (!item.QuotaOffense || newLength != oldLength)
                    await ResourceUsageTracker.RecordStorageAsync(dbContext, uid, user.UserName,
                        StoragePath(RelPath(subdir, item.FileName)), newLength, CancellationToken.None);

                received.Add(item);
                _logger.LogInformation($"Received  '{item.FileName}'.");
                if (item.QuotaOffense)
                    break;
                i++;
            };
            return Ok(received);
        }

        [Route("/api/fsc/addquota/{uname}/{len}")]
        [Authorize("AdministratorOnly")]
        public IActionResult AddQuota(string uname, int len)
        {
            var uid = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var user = dbContext.Users.FirstOrDefault(
                u => u.UserName == uname
            );
            if (user==null) return new BadRequestObjectResult(new { error = "no such use" });
            user.AddQuota(len);
            dbContext.SaveChanges(uid);
            return Ok(len);
        }

        [HttpPost]
        [Route("/api/fsc/mvftd")]
        [Authorize()]
        public async Task<IActionResult> MoveFile([FromBody] RenameFileQuery query)
        {
            if (!ModelState.IsValid) return new BadRequestObjectResult(ModelState);
            var uid = User.GetUserId();
            var user = dbContext.Users.Single(
                u => u.Id == uid
            );
            var info = user.MoveUserFileToDir(query.Id, query.To, siteSettings);
            if (!info.Done) return new BadRequestObjectResult(info);
            await ResourceUsageTracker.MoveStorageAsync(dbContext, uid, StoragePath(query.Id),
                StoragePath(Path.Combine(query.To ?? "", Path.GetFileName(query.Id))), CancellationToken.None);
            return Ok(new { moved = query.Id });
        }

        [HttpPost]
        [Route("/api/fsc/mvf")]
        [Authorize()]
        public async Task<IActionResult> RenameFile([FromBody] RenameFileQuery query)
        {
            if (!ModelState.IsValid) {
                var idvr = new ValidRemoteUserFilePathAttribute();

                return this.BadRequest(new { id = idvr.IsValid(query.Id), to = idvr.IsValid(query.To), errors = ModelState });
            }
            _logger.LogInformation($"Valid move query: {query.Id} => {query.To}");
            var uid = User.GetUserId();
            var user = dbContext.Users.Single(
                u => u.Id == uid
            );
            try {
                var destination = query.To;
                var root = Path.Combine(siteSettings.UserFilesRoot, user.UserName);
                if (System.IO.File.Exists(Path.Combine(root, query.Id)))
                {
                    var result = user.MoveUserFile(query.Id, query.To, siteSettings);
                    if (!result.Done) return new BadRequestObjectResult(result);
                }
                else {
                    var dir = new DirectoryInfo(Path.Combine(root, query.To));
                    if (dir.Exists) destination = Path.Combine(query.To, dir.Name);
                    var result = user.MoveUserDir(query.Id, query.To, siteSettings);
                    if (!result.Done) return new BadRequestObjectResult(result);
                }
                await ResourceUsageTracker.MoveStorageAsync(dbContext, uid, StoragePath(query.Id),
                    StoragePath(destination), CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to rename user file {Path} for {UserId}", query.Id, uid);
                return new BadRequestObjectResult(
                    new FsOperationInfo {
                        Done = false,
                        ErrorCode = ErrorCode.InternalError,
                        ErrorMessage = ex.Message
                });
            }
            return Ok();
        }

        [HttpDelete("{*id}")]
        [ResourceUsageRelief]
        public async Task<IActionResult> RemoveDirOrFile ([ValidRemoteUserFilePath] string id)
        {
            if (!ModelState.IsValid) return new BadRequestObjectResult(ModelState);

            var user = dbContext.Users.Single(
                u => u.Id == User.GetUserId()
            );

            try {
                var result = user.DeleteUserDirOrFile(id, siteSettings);
                if (!result.Done)
                    return new BadRequestObjectResult(result);
                await ResourceUsageTracker.RecordStorageAsync(dbContext, user.Id, user.UserName,
                    StoragePath(id), 0L, CancellationToken.None);
            }

            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to delete user file {Path} for {UserId}", id, user.Id);
                return new BadRequestObjectResult(
                    new FsOperationInfo {
                        Done = false,
                        ErrorCode = ErrorCode.InternalError,
                        ErrorMessage = ex.Message
                });
            }
            return Ok(new { deleted=id });
        }


    }

}

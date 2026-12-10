using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using rules;
using Yavsc.Models;
using Yavsc.Models.Access;
using Yavsc.Server.Helpers;

namespace Yavsc.Services
{
    public class FileSystemAuthManager : IFileSystemAuthManager
    {
        class BelongsToCircle : UserMatch
        {
            public override bool Match(string userId)
            {
                return true;
            }
        }
        class OutOfCircle : UserMatch
        {
            public override bool Match(string userId)
            {
                return false;
            }
        }

        private readonly UserMatch Out = new OutOfCircle();
        private readonly UserMatch In = new BelongsToCircle();

        private readonly ApplicationDbContext _dbContext;

        private readonly SiteSettings SiteSettings;

        readonly RuleSetParser ruleSetParser;

        public FileSystemAuthManager(ApplicationDbContext dbContext, IOptions<SiteSettings> sitesOptions)
        {
            _dbContext = dbContext;
            SiteSettings = sitesOptions.Value;
            ruleSetParser = new RuleSetParser(false);
        }

        /// <summary>
        /// Get the file access info, for a given user, to a given FS absolute path
        /// </summary>
        /// <param name="clientUser"></param>
        /// <param name="providerUserFilePath"></param>
        /// <returns></returns>
        public FileAccessRight GetFilePathAccess(ClaimsPrincipal clientUser, string providerUserFilePath)
        {
            var pathSegments = providerUserFilePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (pathSegments.Length >= 4
                && string.Equals(pathSegments[1], "blogs", StringComparison.OrdinalIgnoreCase))
            {
                if (!long.TryParse(pathSegments[2], out var postId))
                    return FileAccessRight.None;

                var owner = Uri.UnescapeDataString(pathSegments[0]);
                var filePath = Uri.UnescapeDataString(string.Join('/', pathSegments.Skip(3)));
                var post = _dbContext.BlogAttachedFiles
                    .Where(a => a.PostId == postId
                        && a.Post.Author.UserName == owner
                        && a.File.Path == filePath)
                    .Select(a => a.Post)
                    .FirstOrDefault();
                if (post is null)
                    return FileAccessRight.None;

                if (post.AuthorId == clientUser.GetUserId())
                    return FileAccessRight.Read | FileAccessRight.Write;

                if (_dbContext.blogSpotPublications.Any(p => p.PostId == postId)
                    || clientUser.IsInMsRole("Administrator"))
                {
                    return FileAccessRight.Read;
                }

                var userId = clientUser.GetUserId();
                if (!string.IsNullOrEmpty(userId)
                    && _dbContext.CircleAuthorizationToBlogPost.Any(a =>
                        a.BlogPostId == postId
                        && _dbContext.CircleMembers.Any(m =>
                            m.CircleId == a.CircleId && m.MemberId == userId)))
                {
                    return FileAccessRight.Read;
                }

                return FileAccessRight.None;
            }

            var clientUserName = clientUser.GetUserName();
            FileInfo fi = new FileInfo(
                Path.Combine(Config.UserFilesDirName, providerUserFilePath));

            if (providerUserFilePath.StartsWith(clientUserName + '/'))
            {
                return FileAccessRight.Read | FileAccessRight.Write;
            }
            var providerUserName = pathSegments.FirstOrDefault() ?? string.Empty;

            ruleSetParser.Reset();
            var cuserid = clientUser.GetUserId();

            var providerUserId = _dbContext.Users.SingleOrDefault(u => u.UserName == providerUserName)?.Id;
            if (string.IsNullOrEmpty(providerUserId)) return FileAccessRight.None;

            var fileRules = _dbContext.CircleAuthorizationToFile
                .Where(a => a.OwnerId == providerUserId && a.Path == providerUserFilePath)
                .ToList();
            if (fileRules.Count > 0)
            {
                if (string.IsNullOrEmpty(cuserid))
                    return FileAccessRight.None;

                return fileRules
                    .Where(a => _dbContext.CircleMembers.Any(m =>
                        m.CircleId == a.CircleId && m.MemberId == cuserid))
                    .Select(a => a.Access)
                    .Aggregate(FileAccessRight.None, (current, access) => current | access);
            }

            var circles = _dbContext.Circle.Include(mb => mb.Members).Where(c => c.OwnerId == providerUserId).ToArray();
            foreach (var circle in circles)
            {
                if (circle.Members.Any(m => m.MemberId == cuserid))
                    ruleSetParser.Definitions.Add(circle.Name, In);
                else ruleSetParser.Definitions.Add(circle.Name, Out);
            }
            var userFilesDir = new DirectoryInfo(
                Path.Combine(Config.UserFilesDirName, providerUserName));
            var currentACLDir = fi.Directory;
            do
            {
                var aclfileName = Path.Combine(currentACLDir.FullName,
                SiteSettings.AccessListFileName);
                FileInfo accessFileInfo = new FileInfo(aclfileName);
                if (accessFileInfo.Exists)
                    ruleSetParser.ParseFile(accessFileInfo.FullName);
                currentACLDir = currentACLDir.Parent;
            } while (currentACLDir != userFilesDir);


            if (ruleSetParser.Rules.Allow(clientUserName))
            {
                return FileAccessRight.Read;
            }
            return FileAccessRight.None;
            // TODO default user scoped file access policy

        }

        public void SetAccess(long circleId, string normalizedFullPath, FileAccessRight access)
        {
            var pathSegments = normalizedFullPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (pathSegments.Length >= 2
                && string.Equals(pathSegments[1], "blogs", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var providerUserName = pathSegments.FirstOrDefault() ?? string.Empty;
            var providerUserId = _dbContext.Users.SingleOrDefault(u => u.UserName == providerUserName)?.Id;

            if (string.IsNullOrEmpty(providerUserId))
            {
                return;
            }

            var acl = _dbContext.CircleAuthorizationToFile.SingleOrDefault(a =>
                a.CircleId == circleId && a.Path == normalizedFullPath && a.OwnerId == providerUserId);

            if (access == FileAccessRight.None)
            {
                if (acl != null)
                {
                    _dbContext.CircleAuthorizationToFile.Remove(acl);
                }

                _dbContext.SaveChanges();
                return;
            }

            if (acl == null)
            {
                _dbContext.CircleAuthorizationToFile.Add(new CircleAuthorizationToFile
                {
                    CircleId = circleId,
                    Path = normalizedFullPath,
                    OwnerId = providerUserId,
                    Access = access
                });
            }
            else
            {
                acl.Access = access;
            }

            _dbContext.SaveChanges();
        }
    }
}

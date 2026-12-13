using Android.Content;
using Android.OS;
using Android.Provider;
using AndroidX.Core.Content;
using JavaFile = Java.IO.File;
using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Uri = Android.Net.Uri;

namespace PostIt.Android.Services;

internal static class AndroidPackageInstaller
{
    internal static async Task InstallAsync(
        string downloadUrl,
        string version,
        CancellationToken cancellationToken)
    {
        var activity = MainActivity.Current
            ?? throw new InvalidOperationException("L'activite Android n'est pas disponible.");
        var packageUri = new System.Uri(downloadUrl, UriKind.Absolute);
        if (packageUri.Scheme != System.Uri.UriSchemeHttps)
            throw new InvalidDataException("Le telechargement de mise a jour exige HTTPS.");

        if (Build.VERSION.SdkInt >= BuildVersionCodes.O
            && !activity.PackageManager!.CanRequestPackageInstalls())
        {
            var permissionIntent = new Intent(
                Settings.ActionManageUnknownAppSources,
                Uri.Parse($"package:{activity.PackageName}"));
            permissionIntent.AddFlags(ActivityFlags.NewTask);
            activity.StartActivity(permissionIntent);
            throw new InvalidOperationException(
                "Autorisez les installations depuis PostIt, puis relancez la mise a jour.");
        }

        var updateDirectory = new JavaFile(activity.CacheDir, "updates");
        if (!updateDirectory.Exists() && !updateDirectory.Mkdirs())
            throw new IOException("Impossible de creer le dossier de mise a jour.");
        var file = new JavaFile(updateDirectory, $"postit-{Sanitize(version)}.apk");

        using (var client = new HttpClient())
        using (var response = await client.GetAsync(
            packageUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            await using var destination = System.IO.File.Create(file.AbsolutePath);
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await source.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
            await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        if (file.Length() == 0)
        {
            file.Delete();
            throw new InvalidDataException("L'APK telecharge est vide.");
        }

        var contentUri = FileProvider.GetUriForFile(
            activity, $"{activity.PackageName}.fileprovider", file);
        var installIntent = new Intent(Intent.ActionView);
        installIntent.SetDataAndType(contentUri, "application/vnd.android.package-archive");
        installIntent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.NewTask);
        activity.StartActivity(installIntent);
    }

    private static string Sanitize(string version)
        => new(version.Where(character => char.IsLetterOrDigit(character) || character is '.' or '-').ToArray());
}

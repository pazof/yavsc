namespace Yavsc.Models.Billing
{
    /// <summary>
    /// Corps de requête pour attacher un fichier de l'espace perso à un
    /// devis (fournisseur) ou à une demande (client), par son chemin relatif.
    /// </summary>
    public class AttachFileRequest
    {
        public string? Path { get; set; }
    }
}
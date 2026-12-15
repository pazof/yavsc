

# Yavsc
  [![The latest release made in the repository](https://forgejo.pschneider.fr/notazof/yavsc/badges/release.svg)](https://forgejo.pschneider.fr/notazof/yavsc/releases/latest)

C'est une application mettant en oeuvre une prise de contact entre un demandeur de services et son éventuel prestataire associé.

# Statut actuel des actions Forgejo


* [![Build and test](https://forgejo.pschneider.fr/notazof/yavsc/badges/workflows/buildAndTest.yml/badge.svg)](https://forgejo.pschneider.fr/notazof/yavsc/actions?workflow=buildAndTest.yml)

* [![Release](https://forgejo.pschneider.fr/notazof/yavsc/badges/workflows/release.yml/badge.svg)](
https://forgejo.pschneider.fr/notazof/yavsc/actions?workflow=release.yml
)

# Statut actuel des actions GitHub

* [![CodeQL Advanced](https://github.com/pazof/yavsc/actions/workflows/codeql.yml/badge.svg)](https://github.com/pazof/yavsc/actions/workflows/codeql.yml)

* [![Build and Push Yavsc Production Image](https://github.com/pazof/yavsc/actions/workflows/docker-publish-backend.yml/badge.svg)](https://github.com/pazof/yavsc/actions/workflows/docker-publish-backend.yml)


# Documentation

L'architecture, la roadmap et les détails métier sont documentés
sous [`doc/`](./doc/). Voir l'[index de la documentation](./doc/README.md)
pour le sommaire complet. La racine de l'architecture est
[Architecture.md](./doc/Architecture.md).

Pour une prise en main guidee avec agents IA:
- parcours onboarding: [doc/onboarding-agents.md](./doc/onboarding-agents.md)
- playbook d'usage: [doc/agent-playbook.md](./doc/agent-playbook.md)


# Construction et déploiement

## Construction

```bash
sudo dotnet workload restore
dotnet build
```

et, pour execution en environment de développement

```bash
~/workspace/yavsc/Yavsc @ ASPNETCORE_ENV=Development dotnet run
```

## Tests

Utilisez GNU/Makefile (et visitez le code, dans le dossier `test` ):

[TODO] Depuis le répertoire racine:

```bash
make test
```

## Installation / Déploiement / Développement

### les services et l'API

#### Dépendances système au runtime

La génération des devis et factures en PDF (`/api/v1/front/query/{id}/estimate.pdf`,
`BillingController` → `BillViewComponent`) compile un source LaTeX via la commande
système `lualatex` : le TeX est fourni sur l'entrée standard et le PDF est écrit
directement dans le répertoire des factures (`Site.Bills`). `lualatex` doit donc
être installé et opérationnel sur l'hôte qui exécute l'API — typiquement le service
systemd `yavscApi`.

Sous Debian/Ubuntu :

```bash
sudo apt install texlive-binaries texlive-luatex texlive-pictures texlive-fonts-extra
```

- `texlive-binaries` fournit l'exécutable `lualatex` (collection basic).
- `texlive-luatex` fournit les paquets de support chargés au démarrage de lualatex,
  notamment `luaotfload`. Sans lui, lualatex démarre mais s'arrête sur
  `module 'luaotfload-main' not found … Emergency stop` et ne produit aucun PDF.
  (Sur les Debian récents, `luaotfload` a migré de `texlive-latex-extra` vers
  `texlive-luatex` — avoir `texlive-latex-extra` seul ne suffit plus.)
- `texlive-pictures` fournit `tikz`/`pgf`, utilisé pour dessiner les signatures
  du client et du fournisseur en bas du devis (vecteur, pas de PNG).
- `texlive-fonts-extra` fournit la fonte `bera` chargée par le modèle de devis.
  Sans elle, lualatex s'arrête sur `! LaTeX Error: File 'bera.sty' not found`
  (`Emergency stop`, aucun PDF).

Sur un hôte sans `lualatex`, les endpoints PDF renvoient une erreur 500 « PDF
generation failed » ; l'endpoint TeX (`estimate.tex`) reste utilisable et permet
de compiler le document hors-ligne.

### La Prod

`cd srv/Yavsc/contrib` : `make reinstall CONFIGURATION=Release APP_INSTALL_ENV=production`.

puis, pour une première installation
`make install_service`.

## Fonctionnalités (encore en cours de développement)

Elle est censée aboutir à une prise commande,
un payement du client, à une collecte du retour du client, et à un paiement du prestataire de services.

Elle comprendra une gestion des litiges.

Elle expose une messagerie instantanée, disponible depuis un navigateur Web ou depuis l’application mobile,
pouvant garantir la preservation du secret sur toute information personnelle,
du client comme du prestataire.

Le client et le prestataire sont **dès l'inscription** formellement
identifiés par l'application : ils sont authentifiés sur la base
d'un compte nominatif, et **ce n'est qu'au moment de leur premier
acte de facturation** qu'une vérification renforcée est déclenchée
(KYC light côté client, validation du profil professionnel côté
prestataire).

Plus précisément :

* pour le client, lors de la validation d'une commande facturée (de prestation à un prestataire, ou autre).
* pour le prestataire, lors de la validation de son profil professionnel, qui implique l’acquittement de son adhésion forfaitaire.

La séquence logique (et simplifiable) d'une prestation canonique (sans annulation ni reclamation) est la suivante :

1. Une commande intervient auprès d'un prestataire, elle est chiffrée et le paiement est provisionné par PayPal, non collecté.
2. Notifié, le prestataire valide un devis, avec arrhes ou avance. il signe son devis, qui peu contenir des documents attachés à faire signer par le client, un ou des contrats, stockés au format Markdown par le prestataire dans ses contrats à faire signer.
3. à son tour, le client est notifié et signe le devis aussi
4. Les arrhes ou avances sont débitées sur le champ
5. 10 jours avant la date de la prestation le reste du paiement est collecté

Dans le cas des arrhes, à tout moment, jusqu'avant la date et l'heure de la prestation, le client ou le prestataire peuvent annuler:

* Le prestataire peut le faire, en rendant les arrhes majorées de 20%
* Le client peut le faire, en perdant les arrhes.
* Le prestataire peut déléguer à une équipe de son choix un filtrage des demandes des clients.

## Limitations

* **Annulation : partielle et non testée.** Côté client, `HairCutCommandController.ClientCancel` / `ClientCancelConfirm` supprime la commande **sans déclencher de refund PayPal** ni logique arrhes vs avance ; aucune action d'annulation côté prestataire. La description du README (arrhes +20%, avance non-annulable) **n'est pas implémentée**. Cible : câbler `RefundTransaction` et le workflow complet, voir [ROADMAP](../ROADMAP.md).
* **Réclamation post-prestation : aucun support applicatif.** Passée la date de la prestation, le client n'a aucun chemin dans l'UI pour signaler un litige — aucune route, aucun contrôleur, aucun modèle. La fonctionnalité de conciliation est planifiée au **Jalon 5** (cf. [doc/ddd-exploration-2026-06-14.md](../doc/ddd-exploration-2026-06-14.md)) : double vue client/prestataire, dossier de conciliation, décision. En attendant, tout passe par e-mail au propriétaire de l'installation.
* **Paiement : PayPal uniquement, via l'API NVP/SOAP.** Aucun autre PSP n'est intégré (pas de Stripe, pas d'Adyen). L'API NVP/SOAP que PayPal a dépréciée au profit de REST reste fonctionnelle mais n'est plus recommandée par PayPal ; aucune migration n'est planifiée à court terme.
* **Collecte centralisée.** Tous les paiements PayPal transitent par le compte du propriétaire de l'installation — c'est le seul identifiant configuré côté PSP. Les professionnels apparaissent comme tierces parties du point de vue PayPal.
* **Pas de gestion de paie.** Aucune édition de fiche de paye, ni paiement en masse. Seuls les paiements unitaires sus-cités sont supportés.

## Paramétrage

### Fichiers de configuration d'Yavsc.Org

Le paramétrage runtime d'Yavsc.Org se fait via `appsettings-org.json`,
lu par ASP.NET Core selon la convention standard (`appsettings.<ASPNETCORE_ENVIRONMENT>.json`
est fusionné par-dessus). Trois fichiers coexistent dans
`src/Yavsc.Org/`, avec trois rôles distincts :

| Fichier                                      | Rôle                                                                                             | Commité ? |
|----------------------------------------------|--------------------------------------------------------------------------------------------------|-----------|
| `appsettings-org.json`                       | **Modèle**. Valeurs anonymisées (`[Your domaine name]`, `[YOURSMTPHOST]`, …). Sert de référence.| Oui       |
| `appsettings-org.Development.json`           | Surcharge locale pour `ASPNETCORE_ENVIRONMENT=Development`. Concrètement, `Site.Authority` et `Site.ExternalUrl` pointent sur `https://localhost:5001`, `Site.Title`/`Slogan` sont adaptés, et la `ConnectionStrings.YavscConnection` est fournie. **Ignoré par `.gitignore`** (`appsettings-*.*.json`) : chaque développeur crée le sien à partir de ce qui est documenté ici et du modèle `appsettings-org.json`. | Non       |
| `appsettings-org-dist.json`                  | Généré par la cible `copy-binaries` du `contrib/Makefile` (alias `make reinstall`) à partir d'`appsettings-org.json` lors du déploiement, puis copié dans `$(APPDIR)/org`. C'est un clone du modèle, juste renommé pour signaler « à éditer ». | Non       |

**Première installation sur un serveur :**

```bash
cd contrib
make install                # construit, déploie, active systemd
cd /srv/www/yavsc/org       # APPDIR/org pour Yavsc.Org
ls appsettings-org*.json    # -> appsettings-org-dist.json (le modèle, jamais éditer celui-là)
cp appsettings-org-dist.json appsettings-org.json
$EDITOR appsettings-org.json
```

Le `Makefile` renomme `appsettings-org.json` en `appsettings-org-dist.json`
juste avant le `cp -a` vers `$(APPDIR)/org`, et **supprime** la version
`appsettings-org.json` du publish dir. Conséquence : un `make reinstall`
ultérieur n'écrasera jamais ton `appsettings-org.json` édité — il
recopiera un `appsettings-org-dist.json` neuf par-dessus, sans
supprimer ton édition. Si tu veux repartir d'un modèle vierge, supprime
d'abord `appsettings-org.json` du serveur ; sinon, laisse-le en place.

Les trois backends sont déployés dans des répertoires distincts :
`$(APPDIR)/org`, `$(APPDIR)/api` et `$(APPDIR)/blogs`. Les unités systemd
générées utilisent ce sous-répertoire pour leur `WorkingDirectory` et
`ExecStart`, tandis que `HOME` et `APPDATA` restent à la racine de `APPDIR`
afin de conserver les données et clés existantes. Lors d'une migration,
`make reinstall-prod` copie automatiquement chaque
`appsettings-{org,api,blogs}.json` existant à la racine vers son nouveau
sous-répertoire, sans écraser une configuration déjà présente.

**Valeurs minimales à renseigner pour un serveur de production :**

- `Site.Authority` — issuer OIDC visible de l'extérieur (URL exacte sous
  laquelle `/.well-known/openid-configuration` est servi, par exemple
  `https://yavsc.pschneider.fr`). C'est la valeur que PostIt et toutes
  les autres applications clientes passent dans `Authority`.
- `Site.ExternalUrl` — URL canonique du serveur, utilisée pour générer
  les liens absolus dans les e-mails, construire les RedirectUris des
  clients OIDC tiers, etc. **Depuis la migration PKCE de PostIt, le
  seed EF Core d'IdentityServer utilise `Site.ExternalUrl` pour
  autoriser une RedirectUri du client `postit`** : cela permet à PostIt
  d'être lancé depuis une page web de Yavsc.Org (iframe launcher)
  sans rejet `redirect_uri mismatch` de l'OP.
- `ConnectionStrings.YavscConnection` — chaîne de connexion PostgreSQL
  (utilisateur, mot de passe, hôte, base). Privilégier
  `dotnet user-secrets` ou des variables d'environnement `ASPNETCORE_*`
  plutôt qu'un mot de passe en clair dans le fichier.
- Au démarrage, Yavsc.Org applique automatiquement ses migrations EF
  Core. Sur cette base de code, EF Core 10 peut encore lever un
  `PendingModelChangesWarning` malgré des migrations et snapshots déjà
  alignés ; ce faux positif est ignoré sur les contextes PostgreSQL pour
  éviter un démarrage inutilement en mode dégradé. Si une erreur de
  migration apparaît encore en production, elle doit être traitée comme
  une vraie divergence de schéma ou de connexion.
- `Smtp.*` — hôte, port, identifiants SMTP pour l'envoi d'e-mails
  transactionnels.
- `Authentication.PayPal.*` et `Authentication.Google.*` — clés d'API
  pour les fournisseurs d'identité externes utilisés dans les flows
  OAuth/OIDC.

### Administration

Une fois le service disponible, s'enregistrer, et
Visiter l'url `/Administration/Take`

## Une nouvelle activité

On gère les activité en faisant partie du groupe des commerciaux (`FrontOffice`),
on crée des activités en y associant des formulaires de commande et une
classe de paramétrage de profiles professionnels.

# Développement

## Un nouvel environnement d'execution

L'impact de l'usage d'un nouveau nom d’environnement d'execution, à l'heure de cet écrit, ressemble à ceci:

* Ajustement des listes d’environnements cités dans les pages:
  * ~/Views/Shared/_Layout.cshtml
  * ~/Views/Shared/_ValidationScriptsPartial.cshtml
  * ~/Views/Home/Index.cshtml
  * ~/Views/Home/About.cshtml

# 👥 Crédits & Co-auteurs

Ce projet a été développé de manière hybride :
- **Conception, architecture et revue de code :** Paul Schneider
- **Assistance au code et optimisation :** IA générative (Gemini, Google, Claude (Anthropic), https://qoder.com/ (ex-Windsurf))

# Remerciements

Photo de <a href="https://unsplash.com/fr/@dewang?utm_source=unsplash&utm_medium=referral&utm_content=creditCopyText">Dewang Gupta</a>sur <a href="https://unsplash.com/fr/photos/homme-debout-pres-dun-arbre-Mu3T3DmvQQw?utm_source=unsplash&utm_medium=referral&utm_content=creditCopyText">Unsplash</a>

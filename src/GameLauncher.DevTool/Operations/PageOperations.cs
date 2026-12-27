using GameLauncher.Core.Api;
using GameLauncher.Core.Media;
using GameLauncher.Core.Models;

namespace GameLauncher.DevTool.Operations;

/// <summary>The account's profile, and a game's page: details, pictures and devlog.</summary>
internal static class PageOperations
{
    private static readonly Parameter Game =
        new("game", ParameterKind.Text, "The game's slug or id.")
        {
            Required = true,
            FromProject = true,
        };

    private static readonly IReadOnlyList<string> Visibilities = ["draft", "unlisted", "public"];

    private static readonly IReadOnlyList<Parameter> Details =
    [
        new("summary", ParameterKind.Text, "One line, shown on the card."),
        new("description", ParameterKind.Text, "The page's text, in Markdown."),
        new("description-file", ParameterKind.Path, "The same, read from a file."),
        new("release-date", ParameterKind.Text, "Like 2026-12-31."),
        new("category", ParameterKind.Text, "Whether it is a game or something else.")
        {
            Choices = ["game", "other"],
        },
        new("tags", ParameterKind.List, "The whole list, replacing the one it has. Empty clears it."),
    ];

    public static IEnumerable<Operation> All() => [.. Profile(), .. Games(), .. Media(), .. Notes()];

    // --- profile ---------------------------------------------------------------------------

    private static IEnumerable<Operation> Profile()
    {
        yield return new Operation
        {
            Group = "profile",
            Verb = "show",
            Summary = "The publisher's public name, description and picture.",
            ReadOnly = true,
            Run = async (context, cancellationToken) =>
            {
                PublisherProfile profile = await context.Services.Publisher
                    .GetOwnAsync(cancellationToken).ConfigureAwait(false);
                return new OperationResult(
                    $"{profile.DisplayName}\n{(profile.Bio.Length > 0 ? profile.Bio : "(no description)")}\n"
                    + $"Picture: {(profile.AvatarUrl.Length > 0 ? profile.AvatarUrl : "none")}",
                    profile);
            },
        };

        yield return new Operation
        {
            Group = "profile",
            Verb = "edit",
            Summary = "Change the publisher's public description or picture. Everybody sees it at once.",
            Scopes = [TokenScopes.Read, TokenScopes.Profile],
            Parameters =
            [
                new("bio", ParameterKind.Text, "The description. Empty removes it."),
                new("bio-file", ParameterKind.Path, "The same, read from a file."),
                new("picture", ParameterKind.Path, "A PNG, JPEG or WebP file."),
                new("remove-picture", ParameterKind.Flag, "Take the picture away."),
            ],
            Run = async (context, cancellationToken) =>
            {
                string? bio = await context.TextOrFileAsync("bio", cancellationToken).ConfigureAwait(false);
                string? picture = context.Text("picture");
                bool remove = context.Flag("remove-picture");
                if (bio is null && picture is null && !remove)
                {
                    throw NothingToChange("bio, picture or remove-picture");
                }

                if (picture is not null && remove)
                {
                    throw new ToolException(ExitCode.Usage, "Give picture or remove-picture, not both.");
                }

                IPublisherApi api = context.Services.Publisher;
                if (bio is not null)
                {
                    await api.SetBioAsync(PublisherProfile.NormalizeBio(bio), cancellationToken)
                        .ConfigureAwait(false);
                }

                if (picture is not null)
                {
                    byte[] content = await ReadMediaAsync(context, picture, cancellationToken)
                        .ConfigureAwait(false);
                    ServerCapabilities limits = await context.Services.Capabilities
                        .GetAsync(cancellationToken).ConfigureAwait(false);
                    RefuseIf(MediaUploadRules.RejectAvatar(content, limits.Media), picture);
                    await api.SetAvatarAsync(content, cancellationToken).ConfigureAwait(false);
                }
                else if (remove)
                {
                    await api.RemoveAvatarAsync(cancellationToken).ConfigureAwait(false);
                }

                return new OperationResult(
                    "Profile updated.", await api.GetOwnAsync(cancellationToken).ConfigureAwait(false));
            },
        };
    }

    // --- games -----------------------------------------------------------------------------

    private static IEnumerable<Operation> Games()
    {
        yield return new Operation
        {
            Group = "game",
            Verb = "list",
            Summary = "The games this token can see, drafts included.",
            ReadOnly = true,
            Run = async (context, cancellationToken) =>
            {
                List<Game> games = [];
                PagedResult<Game> page;
                int number = 1;
                do
                {
                    page = await context.Services.Catalog.GetMyGamesAsync(
                        new GameQuery
                        {
                            Page = number,
                            PageSize = GameQuery.MaxPageSize,
                            Category = CategoryFilter.All,
                        },
                        cancellationToken).ConfigureAwait(false);
                    games.AddRange(page.Items);
                }
                while (number++ < page.PageCount);

                return new OperationResult(
                    games.Count == 0
                        ? "No games."
                        : string.Join('\n', games.Select(game =>
                            $"{game.Slug}  {game.Title}  ({Describe.Name(game.Visibility)})")),
                    games);
            },
        };

        yield return new Operation
        {
            Group = "game",
            Verb = "show",
            Summary = "One game: its page, versions, builds and pictures, with their ids.",
            ReadOnly = true,
            Parameters = [Game],
            Run = async (context, cancellationToken) =>
            {
                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                return new OperationResult(Overview(detail), detail);
            },
        };

        yield return new Operation
        {
            Group = "game",
            Verb = "create",
            Summary = "Start a new game as a draft that only its publisher sees.",
            Scopes = [TokenScopes.Read, TokenScopes.CreateGames],
            Parameters =
            [
                new("title", ParameterKind.Text, "The name.") { Required = true },
                new("slug", ParameterKind.Text, "The name in its address. Made from the title when absent."),
                .. Details,
            ],
            Run = async (context, cancellationToken) =>
            {
                Game game = await context.Services.Publishing.CreateGameAsync(
                    new CreateGameRequest
                    {
                        Title = context.Required("title"),
                        Slug = context.Text("slug"),
                        Summary = context.Text("summary"),
                        Description = await context
                            .TextOrFileAsync("description", cancellationToken).ConfigureAwait(false),
                        ReleaseDate = context.Date("release-date"),
                        Category = context.Choice<GameCategory>("category"),
                        Tags = context.List("tags"),
                    },
                    cancellationToken).ConfigureAwait(false);

                return new OperationResult(
                    $"Created {game.Title} as a draft. Its slug is {game.Slug}.", game);
            },
        };

        yield return new Operation
        {
            Group = "game",
            Verb = "edit",
            Summary = "Change a game's title, texts, date, category or tags. On a visible game players "
                + "see it at once.",
            Scopes = [TokenScopes.Read, TokenScopes.EditGames],
            Parameters = [Game, new("title", ParameterKind.Text, "The name."), .. Details],
            Run = async (context, cancellationToken) =>
            {
                GameChanges changes = new()
                {
                    Title = context.Text("title"),
                    Summary = context.Text("summary"),
                    Description = await context
                        .TextOrFileAsync("description", cancellationToken).ConfigureAwait(false),
                    ReleaseDate = context.Date("release-date"),
                    Category = context.Choice<GameCategory>("category"),
                    Tags = context.List("tags"),
                };
                if (changes == new GameChanges())
                {
                    throw NothingToChange("title, summary, description, release-date, category or tags");
                }

                Game game = await context.Services.Publishing
                    .UpdateGameAsync(context.GameName, changes, cancellationToken).ConfigureAwait(false);
                return new OperationResult($"{game.Title} updated.", game);
            },
        };

        yield return new Operation
        {
            Group = "game",
            Verb = "visibility",
            Summary = "Decide who sees a game: draft (its publisher), unlisted (who has the link) or public.",
            Scopes = [TokenScopes.Read, TokenScopes.Visibility],
            Parameters =
            [
                Game,
                new("to", ParameterKind.Text, "The new visibility.")
                {
                    Required = true,
                    Choices = Visibilities,
                },
            ],
            Plan = async (context, cancellationToken) =>
            {
                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                GameVisibility to = TargetVisibility(context);
                return to == detail.Game.Visibility
                    ? null
                    : new OperationPlan(
                        $"{detail.Game.Title} goes from {Describe.Name(detail.Game.Visibility)} to "
                        + $"{Describe.Name(to)}.",
                        [
                            Describe.Audience(detail.Game with { Visibility = to }).Split(':')[1].Trim(),
                            detail.Versions.Any(version => version.Published)
                                ? "Published versions: " + string.Join(
                                    ", ",
                                    detail.Versions.Where(version => version.Published)
                                        .Select(version => version.Semver)) + "."
                                : "It has no published version, so there is nothing to install yet.",
                        ]);
            },
            Run = async (context, cancellationToken) =>
            {
                Game game = await context.Services.Publishing.UpdateGameAsync(
                    context.GameName,
                    new GameChanges { Visibility = TargetVisibility(context) },
                    cancellationToken).ConfigureAwait(false);
                return new OperationResult($"{game.Title} is now {Describe.Name(game.Visibility)}.", game);
            },
        };

        yield return new Operation
        {
            Group = "game",
            Verb = "delete",
            Summary = "Delete a game with everything under it. There is no way back.",
            Scopes = [TokenScopes.Read, TokenScopes.Delete],
            Parameters = [Game],
            Plan = async (context, cancellationToken) =>
            {
                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                PagedResult<PatchNote> notes = await context.Services.Catalog
                    .GetPatchNotesAsync(context.GameName, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                return new OperationPlan(
                    $"{detail.Game.Title} ({Describe.Name(detail.Game.Visibility)}) is deleted for good.",
                    [
                        $"{detail.Versions.Count} version(s): "
                            + (detail.Versions.Count == 0
                                ? "none"
                                : string.Join(", ", detail.Versions.Select(Describe.Version))),
                        $"{detail.Builds.Count} build(s), "
                            + Describe.Size(detail.Builds.Sum(build => build.TotalSizeBytes)),
                        $"{detail.Media.Count} picture(s) and video(s), {notes.Total} devlog note(s)",
                        "It leaves every player's library. Copies already installed keep working and "
                            + "are never updated again.",
                        "To hide it instead, set its visibility to draft.",
                    ]);
            },
            Run = async (context, cancellationToken) =>
            {
                Game game = (await context.GameAsync(cancellationToken).ConfigureAwait(false)).Game;
                await context.Services.Publishing.DeleteGameAsync(game.Id, cancellationToken)
                    .ConfigureAwait(false);
                return new OperationResult($"{game.Title} deleted.", new { deleted = game.Id });
            },
        };
    }

    private static GameVisibility TargetVisibility(OperationContext context)
    {
        context.Required("to");
        return context.Choice<GameVisibility>("to")!.Value;
    }

    internal static string Overview(GameDetail detail)
    {
        List<string> lines =
        [
            $"{detail.Game.Title}  ({detail.Game.Slug}, {Describe.Name(detail.Game.Visibility)})",
        ];
        if (detail.Game.Summary.Length > 0)
        {
            lines.Add(detail.Game.Summary);
        }

        lines.Add(detail.Versions.Count == 0 ? "No versions." : "Versions:");
        foreach (GameVersion version in detail.Versions)
        {
            lines.Add($"  {Describe.Version(version)}, {Describe.Name(version.Stage)}");
            lines.AddRange(Describe.BuildsOf(detail, version)
                .Select(build => $"    {Describe.Build(build)}  [{build.Id}]"));
        }

        if (detail.Media.Count > 0)
        {
            lines.Add("Pictures and videos:");
            lines.AddRange(detail.Media.Select(media =>
                $"  {Describe.Name(media.Kind)}  {media.AltText}  [{media.Id}]"));
        }

        return string.Join('\n', lines);
    }

    // --- media -----------------------------------------------------------------------------

    private static IEnumerable<Operation> Media()
    {
        Parameter id = new("id", ParameterKind.Text, "The picture's id, from `media list`.")
        {
            Required = true,
        };
        Parameter alt = new("alt", ParameterKind.Text, "What it shows, for who cannot see it.");
        Parameter order = new("order", ParameterKind.Number, "Its place in the gallery, lowest first.");

        yield return new Operation
        {
            Group = "media",
            Verb = "list",
            Summary = "A game's pictures and videos, with their ids.",
            ReadOnly = true,
            Parameters = [Game],
            Run = async (context, cancellationToken) =>
            {
                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                return new OperationResult(
                    detail.Media.Count == 0
                        ? "No pictures."
                        : string.Join('\n', detail.Media.Select(media =>
                            $"{media.Id}  {Describe.Name(media.Kind)}  {Describe.Size(media.SizeBytes)}  "
                            + $"{media.AltText}")),
                    detail.Media);
            },
        };

        yield return new Operation
        {
            Group = "media",
            Verb = "add",
            Summary = "Upload a picture or video to a game's page. A new cover, banner or logo takes the "
                + "place of the one there. On a visible game players see it at once.",
            Scopes = [TokenScopes.Read, TokenScopes.Media],
            Slow = true,
            Parameters =
            [
                Game,
                new("file", ParameterKind.Path, "PNG, JPEG or WebP; MP4 or WebM for a video.")
                {
                    Required = true,
                },
                new("kind", ParameterKind.Text, "What it is on the page.")
                {
                    Required = true,
                    Choices = ["cover", "banner", "logo", "screenshot", "video"],
                },
                alt,
                order,
            ],
            Run = async (context, cancellationToken) =>
            {
                string file = context.Required("file");
                context.Required("kind");
                MediaKind kind = context.Choice<MediaKind>("kind")!.Value;
                byte[] content = await ReadMediaAsync(context, file, cancellationToken).ConfigureAwait(false);
                string altText = context.Text("alt") ?? string.Empty;

                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                ServerCapabilities limits = await context.Services.Capabilities
                    .GetAsync(cancellationToken).ConfigureAwait(false);
                RefuseIf(
                    MediaUploadRules.Reject(
                        content, kind, altText, detail.Media.Count(media => media.Kind == kind), limits.Media),
                    file);

                GameMedia stored = await context.Services.Publishing.UploadMediaAsync(
                    detail.Game.Id,
                    new MediaUpload
                    {
                        Kind = kind,
                        Content = content,
                        AltText = altText,
                        SortOrder = context.Number("order")
                            ?? detail.Media.Where(media => media.Kind == kind)
                                .Select(media => media.SortOrder + 1).DefaultIfEmpty(0).Max(),
                    },
                    cancellationToken).ConfigureAwait(false);
                return new OperationResult($"Added a {Describe.Name(kind)} to {detail.Game.Title}.", stored);
            },
        };

        yield return new Operation
        {
            Group = "media",
            Verb = "edit",
            Summary = "Change how a picture is described or where it sits. To change the picture, add another.",
            Scopes = [TokenScopes.Media],
            Parameters = [id, alt, order],
            Run = async (context, cancellationToken) =>
            {
                if (!context.Has("alt") && !context.Has("order"))
                {
                    throw NothingToChange("alt or order");
                }

                GameMedia media = await context.Services.Publishing.UpdateMediaAsync(
                    context.Required("id"),
                    new MediaChanges { AltText = context.Text("alt"), SortOrder = context.Number("order") },
                    cancellationToken).ConfigureAwait(false);
                return new OperationResult("Picture updated.", media);
            },
        };

        yield return new Operation
        {
            Group = "media",
            Verb = "delete",
            Summary = "Delete a picture or video from a game's page.",
            Scopes = [TokenScopes.Read, TokenScopes.Media],
            Parameters = [Game, id],
            Plan = async (context, cancellationToken) =>
            {
                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                GameMedia media = detail.Media.FirstOrDefault(item => item.Id == context.Required("id"))
                    ?? throw new ToolException(
                        ExitCode.NotFound, $"{detail.Game.Title} has no picture {context.Text("id")}.");
                return new OperationPlan(
                    $"A {Describe.Name(media.Kind)} of {detail.Game.Title} is deleted for good.",
                    [
                        media.AltText.Length > 0 ? $"It shows: {media.AltText}" : "It has no description.",
                        media.Url,
                    ]);
            },
            Run = async (context, cancellationToken) =>
            {
                string media = context.Required("id");
                await context.Services.Publishing.DeleteMediaAsync(media, cancellationToken)
                    .ConfigureAwait(false);
                return new OperationResult("Picture deleted.", new { deleted = media });
            },
        };
    }

    private static async Task<byte[]> ReadMediaAsync(
        OperationContext context, string path, CancellationToken cancellationToken)
    {
        string file = context.ExistingFile(path);
        ServerCapabilities limits = await context.Services.Capabilities
            .GetAsync(cancellationToken).ConfigureAwait(false);

        // Before it is read: this is somebody's file name, and it may be a build by mistake.
        long most = Math.Max(limits.Media.MaxBytes, limits.Media.MaxVideoBytes);
        long size = new FileInfo(file).Length;
        return size > most
            ? throw new ToolException(
                ExitCode.Refused,
                $"{path} is {Describe.Size(size)}, and the server takes up to {Describe.Size(most)}.")
            : await File.ReadAllBytesAsync(file, cancellationToken).ConfigureAwait(false);
    }

    private static void RefuseIf(MediaRejection? rejection, string file)
    {
        if (rejection is null)
        {
            return;
        }

        string reason = rejection.Reason switch
        {
            MediaFailure.Empty => "is empty",
            MediaFailure.TooLarge or MediaFailure.VideoTooLarge =>
                $"is over the limit of {Describe.Size(rejection.Limit)}",
            MediaFailure.UnsupportedFormat => "is not a PNG, JPEG or WebP picture",
            MediaFailure.UnsupportedVideoFormat => "is not an MP4 or WebM video",
            MediaFailure.AltTextTooLong => $"has a description over {rejection.Limit} characters",
            MediaFailure.GalleryFull or MediaFailure.VideoGalleryFull =>
                $"does not fit: the page already has {rejection.Limit}, the most it can hold",
            _ => "is a video, and this server has none",
        };
        throw new ToolException(ExitCode.Refused, $"{file} {reason}.");
    }

    // --- devlog ----------------------------------------------------------------------------

    private static IEnumerable<Operation> Notes()
    {
        Parameter id = new("id", ParameterKind.Text, "The note's id, from `notes list`.") { Required = true };
        Parameter[] content =
        [
            new("body", ParameterKind.Text, "The text, in Markdown."),
            new("body-file", ParameterKind.Path, "The same, read from a file."),
            new("version", ParameterKind.Text, "The version it is about. Empty when it is about none."),
        ];

        yield return new Operation
        {
            Group = "notes",
            Verb = "list",
            Summary = "A game's devlog notes, drafts included, with their ids.",
            ReadOnly = true,
            Parameters = [Game],
            Run = async (context, cancellationToken) =>
            {
                IReadOnlyList<PatchNote> notes = await NotesAsync(context, cancellationToken)
                    .ConfigureAwait(false);
                return new OperationResult(
                    notes.Count == 0
                        ? "No devlog notes."
                        : string.Join('\n', notes.Select(note =>
                            $"{note.Id}  {note.Title}  ({(note.Published ? "published" : "draft")})")),
                    notes);
            },
        };

        yield return new Operation
        {
            Group = "notes",
            Verb = "add",
            Summary = "Write a devlog note as a draft. `notes publish` shows it to players.",
            Scopes = [TokenScopes.Read, TokenScopes.Devlog],
            Parameters = [Game, new("title", ParameterKind.Text, "Its title.") { Required = true }, .. content],
            Run = async (context, cancellationToken) =>
            {
                PatchNote note = await context.Services.Publishing.CreatePatchNoteAsync(
                    context.GameName,
                    new CreatePatchNoteRequest
                    {
                        Title = context.Required("title"),
                        BodyMarkdown = await context.TextOrFileAsync("body", cancellationToken)
                            .ConfigureAwait(false) ?? string.Empty,
                        VersionId = await VersionIdAsync(context, cancellationToken).ConfigureAwait(false),
                    },
                    cancellationToken).ConfigureAwait(false);
                return new OperationResult($"Draft note \"{note.Title}\" written. Its id is {note.Id}.", note);
            },
        };

        yield return new Operation
        {
            Group = "notes",
            Verb = "edit",
            Summary = "Change a devlog note. On a published one readers see it at once.",
            Scopes = [TokenScopes.Read, TokenScopes.Devlog],
            Parameters = [Game, id, new("title", ParameterKind.Text, "Its title."), .. content],
            Run = async (context, cancellationToken) =>
            {
                PatchNoteChanges changes = new()
                {
                    Title = context.Text("title"),
                    BodyMarkdown = await context.TextOrFileAsync("body", cancellationToken)
                        .ConfigureAwait(false),
                    VersionId = await VersionIdAsync(context, cancellationToken).ConfigureAwait(false),
                };
                if (changes == new PatchNoteChanges())
                {
                    throw NothingToChange("title, body or version");
                }

                PatchNote note = await context.Services.Publishing
                    .UpdatePatchNoteAsync(context.Required("id"), changes, cancellationToken)
                    .ConfigureAwait(false);
                return new OperationResult($"Note \"{note.Title}\" updated.", note);
            },
        };

        yield return NoteChange(
            "publish",
            "Show a devlog note to everyone who can see the game.",
            "is published",
            note => note.Published ? null : ["Everyone who can see the game can read it."],
            async (context, note, cancellationToken) => await context.Services.Publishing
                .UpdatePatchNoteAsync(
                    note.Id, new PatchNoteChanges { Published = true }, cancellationToken)
                .ConfigureAwait(false));

        yield return NoteChange(
            "withdraw",
            "Turn a published devlog note back into a draft.",
            "becomes a draft again",
            note => note.Published ? ["Readers no longer see it. It can be published again."] : null,
            async (context, note, cancellationToken) => await context.Services.Publishing
                .UpdatePatchNoteAsync(
                    note.Id, new PatchNoteChanges { Published = false }, cancellationToken)
                .ConfigureAwait(false));

        yield return NoteChange(
            "delete",
            "Delete a devlog note.",
            "is deleted for good",
            note =>
            [
                note.Published ? "It is published, and readers lose it." : "It is a draft.",
                $"Its text is {note.BodyMarkdown.Length} characters long.",
            ],
            async (context, note, cancellationToken) =>
            {
                await context.Services.Publishing.DeletePatchNoteAsync(note.Id, cancellationToken)
                    .ConfigureAwait(false);
                return new { deleted = note.Id };
            });

        Operation NoteChange(
            string verb,
            string summary,
            string outcome,
            Func<PatchNote, IReadOnlyList<string>?> consequences,
            Func<OperationContext, PatchNote, CancellationToken, Task<object>> apply) => new()
            {
                Group = "notes",
                Verb = verb,
                Summary = summary,
                Scopes = [TokenScopes.Read, TokenScopes.Devlog],
                Parameters = [Game, id],
                Plan = async (context, cancellationToken) =>
                {
                    PatchNote note = await NoteAsync(context, cancellationToken).ConfigureAwait(false);
                    return consequences(note) is { } lines
                        ? new OperationPlan($"The devlog note \"{note.Title}\" {outcome}.", lines)
                        : null;
                },
                Run = async (context, cancellationToken) =>
                {
                    PatchNote note = await NoteAsync(context, cancellationToken).ConfigureAwait(false);
                    object data = await apply(context, note, cancellationToken).ConfigureAwait(false);
                    return new OperationResult($"The devlog note \"{note.Title}\" {outcome}.", data);
                },
            };
    }

    private static async Task<PatchNote> NoteAsync(
        OperationContext context, CancellationToken cancellationToken)
    {
        string id = context.Required("id");
        IReadOnlyList<PatchNote> notes = await NotesAsync(context, cancellationToken).ConfigureAwait(false);
        return notes.FirstOrDefault(note => note.Id == id)
            ?? throw new ToolException(ExitCode.NotFound, $"{context.GameName} has no note {id}.");
    }

    private static async Task<IReadOnlyList<PatchNote>> NotesAsync(
        OperationContext context, CancellationToken cancellationToken)
    {
        List<PatchNote> notes = [];
        PagedResult<PatchNote> page;
        int number = 1;
        do
        {
            page = await context.Services.Catalog
                .GetPatchNotesAsync(context.GameName, number, 100, cancellationToken)
                .ConfigureAwait(false);
            notes.AddRange(page.Items);
        }
        while (number++ < page.PageCount);

        return notes;
    }

    /// <summary>Null leaves it alone, and empty detaches the note from its version.</summary>
    private static async Task<string?> VersionIdAsync(
        OperationContext context, CancellationToken cancellationToken)
    {
        string? version = context.Text("version");
        return string.IsNullOrEmpty(version)
            ? version
            : context.Version(await context.GameAsync(cancellationToken).ConfigureAwait(false)).Id;
    }

    private static ToolException NothingToChange(string fields) =>
        new(ExitCode.Usage, $"Nothing to change: give {fields}.");
}

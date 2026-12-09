using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jellyfin.Extensions;
using Jellyfin.Plugin.MediaBar.Configuration;
using Jellyfin.Plugin.MediaBar.JellyfinVersionSpecific;
using Jellyfin.Plugin.MediaBar.Model;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.MediaBar.Helpers
{
    public static class TransformationPatches
    {
        public static string AvatarsList(PatchRequestPayload payload)
        {
            IPlaylistManager playlistManager = MediaBarPlugin.Instance.ServiceProvider.GetRequiredService<IPlaylistManager>();
            IUserManager userManager = MediaBarPlugin.Instance.ServiceProvider.GetRequiredService<IUserManager>();

            return AvatarsList(payload, playlistManager, userManager) ?? "";
        }
        
        private static string? AvatarsList(PatchRequestPayload payload, IPlaylistManager playlistManager, IUserManager userManager)
        {
            if (MediaBarPlugin.Instance.Configuration.UseAvatarsFile)
            {
                return payload.Contents;
            }
            
            IEnumerable<Guid> allUserIds = userManager.GetAllUserIds();

            Playlist? playlist = null;
            Guid? userIdToUse = null;

            foreach (Guid userId in allUserIds)
            {
                playlist = playlistManager.GetPlaylists(userId)
                    .FirstOrDefault(x => x.Name == MediaBarPlugin.Instance.Configuration.AvatarsPlaylist);

                if (playlist != null)
                {
                    userIdToUse = userId;
                    break;
                }
            }

            if (playlist == null || userIdToUse == null)
            {
                return payload.Contents;
            }

            IEnumerable<Tuple<LinkedChild, BaseItem>> itemsRaw = playlist.GetManageableItems()
                .Where(i => i.Item2.IsVisible(userManager.GetUserById(userIdToUse.Value)));

            StringWriter stringWriter = new StringWriter();

            stringWriter.WriteLine(MediaBarPlugin.Instance.Configuration.AvatarsPlaylist);
                
            List<Guid> idsWritten = new List<Guid>();
                
            foreach (Tuple<LinkedChild, BaseItem> item in itemsRaw)
            {
                BaseItem itemToUse = item.Item2;
                if (item.Item2 is Episode episode)
                {
                    itemToUse = episode.Series;
                }

                if (!idsWritten.Contains(itemToUse.Id))
                {
                    idsWritten.Add(itemToUse.Id);
                }
            }

            idsWritten.Shuffle();

            foreach (Guid id in idsWritten)
            {
                // For some reason the JF api doesn't treat GUIDs correctly
                stringWriter.WriteLine(id.ToString().Replace("-", ""));
            }
            
            return stringWriter.ToString();
        }
        
        public static string IndexHtml(PatchRequestPayload payload)
        {
            if (MediaBarPlugin.Instance.Configuration.Enabled == MediaBarState.Disabled)
            {
                return payload.Contents ?? string.Empty;
            }
            
            Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"{typeof(MediaBarPlugin).Namespace}.Inject.index.html")!;
            using TextReader reader = new StreamReader(stream);

            string importedHtml = reader
                .ReadToEnd()
                .Replace("{{AssetBaseUrl}}", ResolveAssetBaseUrl())
                .Replace("{{MediaBarConfig}}", SerializeWebConfig());

            // Evaluator rather than a replacement string: the settings can carry "$" (custom SVGs),
            // which a replacement string would treat as a substitution token.
            string regex = Regex.Replace(payload.Contents!, "(</head>)", match => importedHtml + match.Value);

            return regex;
        }

        // The admin settings in the shape slideshowpure.js 6.0+ reads from window.MediaBarConfig
        // when it loads (-1 keeps its default), so they are in place before the first slide is built.
        // Keys follow its CONFIG names; MaxTvShows is maxSeries there.
        private static string SerializeWebConfig()
        {
            WebConfig config = MediaBarPlugin.Instance.Configuration.WebConfig;

            Dictionary<string, object?> values = new Dictionary<string, object?>
            {
                ["imageSvgs"] = new Dictionary<string, string?>
                {
                    ["freshTomato"] = config.ImageSvgs.FreshTomato,
                    ["rottenTomato"] = config.ImageSvgs.RottenTomato,
                },
                ["shuffleInterval"] = config.ShuffleInterval,
                ["retryInterval"] = config.RetryInterval,
                ["minSwipeDistance"] = config.MinSwipeDistance,
                ["loadingCheckInterval"] = config.LoadingCheckInterval,
                ["maxPlotLength"] = config.MaxPlotLength,
                ["maxMovies"] = config.MaxMovies,
                ["maxSeries"] = config.MaxTvShows,
                ["maxItems"] = config.MaxItems,
                ["preloadCount"] = config.PreloadCount,
                ["fadeTransitionDuration"] = config.FadeTransitionDuration,
                ["slideAnimationEnabled"] = config.SlideAnimationEnabled,
                ["syncPageBackdrop"] = config.SyncPageBackdrop,
                ["enableTrailers"] = config.EnableTrailers,
            };

            // The default encoder escapes <, > and &, so the result is safe inside an inline <script>.
            return JsonSerializer.Serialize(values);
        }

        private static string ResolveAssetBaseUrl()
        {
            PluginConfiguration config = MediaBarPlugin.Instance.Configuration;
            string version = config.VersionString.Trim();

            if (PluginConfiguration.UsesEmbeddedAssets(version, config.AllowUnpinnedRefs))
            {
                // Relative to /web/ so it resolves when Jellyfin is hosted under a base path
                return "../MediaBar";
            }

            if (string.Equals(version, "latest", StringComparison.OrdinalIgnoreCase))
            {
                // "latest" is not a git ref; it has always meant the main branch
                version = "main";
            }

            return $"https://cdn.jsdelivr.net/gh/IAmParadox27/jellyfin-plugin-media-bar@{version}";
        }

        public static string HomeHtmlChunk(PatchRequestPayload payload)
        {
            Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"{typeof(MediaBarPlugin).Namespace}.Inject.home-html.chunk.js")!;
            using TextReader reader = new StreamReader(stream);

            string regex = Regex.Replace(payload.Contents!, "(id=\"homeTab\" data-index=\"0\">)", $"$1{reader.ReadToEnd()}");
            
            return regex;
        }

        public static string MainBundle(PatchRequestPayload payload)
        {
            string replacementText =
                "window.PlaybackManager=this.playbackManager;console.log(\"PlaybackManager is now globally available:\",window.PlaybackManager);";
            
            string regex = Regex.Replace(payload.Contents!, @"(this\.playbackManager=e,)", $"$1{replacementText}");

            return regex;
        }
    }
}
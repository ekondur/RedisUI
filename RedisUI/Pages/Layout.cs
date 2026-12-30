using System.Text.Encodings.Web;
using System.Text.Json;
using RedisUI.Models;

namespace RedisUI.Pages;

public static class Layout
{
    public static string Build(LayoutModel model, RedisUISettings settings)
    {
        var encode = HtmlEncoder.Default;
        var config = JsonSerializer.Serialize(new
        {
            basePath = settings.Path, csrfToken = model.AntiForgeryToken, csrfHeaderName = settings.AntiForgeryHeaderName,
            connection = model.Connection, database = model.CurrentDb, canEdit = model.CanEdit, canDelete = model.CanDelete,
            supportsTransfer = model.SupportsTransfer, canAudit = model.CanAudit, canEditElements = model.CanEditElements,
            stringPreviewCount = Math.Clamp(settings.StringPreviewBytes, 1, Math.Max(1, settings.MaxStringPreviewBytes)),
            collectionPreviewCount = Math.Clamp(settings.ValuePreviewPageSize, 1, Math.Max(1, settings.MaxValuePreviewPageSize)),
            maxPageSize = Math.Max(1, settings.MaxPageSize)
        });
        var connections = new[] { "default" }.Concat(settings.Connections.Select(x => x.Name));
        var options = string.Join("", connections.Select(name => $"<option value=\"{encode.Encode(name)}\"{(name == model.Connection ? " selected" : "")}>{encode.Encode(name)}</option>"));
        var databases = string.Join("", model.DbList.Select(db => db.StartsWith("db") ? db[2..] : db)
            .Append(model.CurrentDb.ToString()).Distinct().Select(db => $"<option value=\"{encode.Encode(db)}\"></option>"));
        return $$"""
            <!doctype html><html lang="en"><head><meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>RedisUI · {{encode.Encode(model.Environment)}}</title>
            <link rel="stylesheet" href="{{encode.Encode(settings.CssLink)}}" crossorigin="anonymous">
            <style>{{Resources.Read("app.css")}}</style></head><body>
            <header class="topbar">
              <div class="nav-row">
                <a id="keysLink" class="brand" href="{{encode.Encode(settings.Path)}}">
                  <svg width="25" height="25" viewBox="0 0 24 24" fill="#ff655d" aria-hidden="true">
                    <path d="M12 1 24 6 12 11 0 6Z M0 11l3-1.3 9 3.8 9-3.8 3 1.3-12 5Z M0 16l3-1.3 9 3.8 9-3.8 3 1.3-12 5Z"/>
                  </svg>RedisUI
                </a>
                <span class="environment {{(model.Environment.Equals("production", StringComparison.OrdinalIgnoreCase) ? "production" : "")}}">{{encode.Encode(model.Environment)}}</span>
                <nav aria-label="Main">
                  <a id="browseLink" href="{{encode.Encode(settings.Path)}}">Keys</a>
                  <a id="statisticsLink" href="{{encode.Encode(settings.Path)}}/statistics">Statistics</a>
                  <button id="themeToggle" type="button" aria-label="Dark mode">
                    <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" aria-hidden="true">
                      <path class="moon" d="M21 13A9 9 0 0 1 11 3a9 9 0 1 0 10 10Z"/>
                      <g class="sun"><circle cx="12" cy="12" r="4"/><path d="M12 2v2m0 16v2M2 12h2m16 0h2M5 5l1.5 1.5m11 11L19 19M5 19l1.5-1.5m11-11L19 5"/></g>
                    </svg>
                  </button>
                </nav>
              </div>
              <div class="db-strip">
                <div class="db-row">
                  <div class="db-controls">
                    <label>Connection <select id="connectionSelect">{{options}}</select></label>
                    <label>Database <input id="databaseInput" type="number" min="0" list="databases" value="{{model.CurrentDb}}"></label>
                    <datalist id="databases">{{databases}}</datalist>
                    <button id="databaseGo" class="primary">Open DB</button>
                  </div>
                  <div class="db-info">
                    <span><strong id="databaseSize">{{encode.Encode(model.DbSize)}}</strong> <span id="keyUnit">{{(model.DbSize == "1" ? "key" : "keys")}}</span></span>
                    <span class="permissions">{{(model.CanEdit ? "Can edit" : "Editing disabled")}} · {{(model.CanDelete ? "Can delete" : "Deletion disabled")}}</span>
                  </div>
                </div>
              </div>
            </header>
            <main><div id="notice" role="status" aria-live="polite" hidden></div>{{model.Section}}</main>
            <script id="redis-config" type="application/json">{{config}}</script>
            <script>{{Resources.Read("app.js")}}</script>
            </body></html>
            """;
    }
}

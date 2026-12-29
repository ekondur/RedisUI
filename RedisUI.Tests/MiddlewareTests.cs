using System.Text;
using Microsoft.AspNetCore.Http;
using RedisUI;
using RedisUI.Infra;
using RedisUI.Models;
using RedisUI.Pages;
using Xunit;

namespace RedisUI.Tests;

public partial class MiddlewareTests
{
    [Fact]
    public async Task InvokeAsync_PassesThrough_ForNonRedisPath()
    {
        var provider = new FakeRedisUIDataProvider();
        var nextCalled = false;
        var middleware = CreateMiddleware(
            _ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            },
            new RedisUISettings { DataProvider = provider });

        var context = CreateContext("/health");

        await middleware.InvokeAsync(context);

        Assert.True(nextCalled);
    }

    [Fact]
    public async Task InvokeAsync_DoesNotMatchSimilarPrefix()
    {
        var nextCalled = false;
        var middleware = CreateMiddleware(
            _ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            },
            new RedisUISettings { DataProvider = new FakeRedisUIDataProvider() });

        var context = CreateContext("/redisfoo");

        await middleware.InvokeAsync(context);

        Assert.True(nextCalled);
    }

    [Fact]
    public async Task InvokeAsync_ReturnsForbidden_WhenAuthorizationFails()
    {
        var middleware = CreateMiddleware(
            _ => Task.CompletedTask,
            new RedisUISettings
            {
                DataProvider = new FakeRedisUIDataProvider(),
                AuthorizationFilter = new DenyAuthorizationFilter()
            });

        var context = CreateContext("/redis");

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    [Fact]
    public async Task InvokeAsync_ReturnsBadRequest_ForInvalidPageParameter()
    {
        var middleware = CreateMiddleware(
            _ => Task.CompletedTask,
            new RedisUISettings { DataProvider = new FakeRedisUIDataProvider() });

        var context = CreateContext("/redis?page=oops");

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        Assert.Contains("Invalid 'page' query parameter.", await ReadBodyAsync(context));
    }

    [Fact]
    public async Task InvokeAsync_RejectsPostWithoutCsrfToken()
    {
        var middleware = CreateMiddleware(
            _ => Task.CompletedTask,
            new RedisUISettings { DataProvider = new FakeRedisUIDataProvider() });

        var context = CreateContext("/redis", method: "POST");
        SetJsonBody(context, """{"DelKey":"users:1"}""");

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        Assert.Contains("Invalid CSRF token.", await ReadBodyAsync(context));
    }

    [Fact]
    public async Task InvokeAsync_AllowsPostWithCsrfToken_AndMutates()
    {
        var provider = new FakeRedisUIDataProvider();
        var middleware = CreateMiddleware(
            _ => Task.CompletedTask,
            new RedisUISettings { DataProvider = provider });

        var context = CreateContext("/redis", method: "POST");
        SetJsonBody(context, """{"DelKey":"users:1","InsertKey":"users:2","InsertValue":"ok"}""");
        context.Request.Headers["Cookie"] = "RedisUI.AntiForgery=test-token";
        context.Request.Headers["X-RedisUI-CSRF"] = "test-token";

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status204NoContent, context.Response.StatusCode);
        Assert.Equal("users:1", provider.LastDeletedKey);
        Assert.Equal("users:2", provider.LastInsertedKey);
        Assert.Equal("ok", provider.LastInsertedValue);
    }

    [Fact]
    public async Task InvokeAsync_ReturnsJsonPreview_ForValueEndpoint()
    {
        var provider = new FakeRedisUIDataProvider
        {
            Preview = new KeyValuePreviewModel
            {
                Name = "users:1",
                KeyType = "String",
                Value = "preview",
                ViewerFormat = "text",
                ValueSizeBytes = 20,
                Offset = 5,
                NextOffset = 12,
                Count = 7,
                TotalItems = 20,
                PagingUnit = "bytes",
                PageMode = "offset",
                HasMore = true
            }
        };
        var middleware = CreateMiddleware(
            _ => Task.CompletedTask,
            new RedisUISettings { DataProvider = provider });

        var context = CreateContext("/redis/value?db=2&key=users%3A1&offset=5&count=7&cursor=abc");

        await middleware.InvokeAsync(context);

        var body = await ReadBodyAsync(context);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.StartsWith("application/json", context.Response.ContentType);
        Assert.Contains("\"value\":\"preview\"", body);
        Assert.Equal(2, provider.LastPreviewDatabase);
        Assert.Equal("users:1", provider.LastPreviewKey);
        Assert.Equal(5, provider.LastPreviewOffset);
        Assert.Equal(7, provider.LastPreviewCount);
        Assert.Equal("abc", provider.LastPreviewCursor);
    }

    [Fact]
    public async Task InvokeAsync_ReturnsBadRequest_ForValueEndpointWithoutKey()
    {
        var middleware = CreateMiddleware(
            _ => Task.CompletedTask,
            new RedisUISettings { DataProvider = new FakeRedisUIDataProvider() });

        var context = CreateContext("/redis/value");

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        Assert.Contains("The 'key' query parameter is required.", await ReadBodyAsync(context));
    }

    [Fact]
    public async Task InvokeAsync_DoesNotExposeExceptionMessage_ForValueEndpointFailure()
    {
        var provider = new FakeRedisUIDataProvider
        {
            PreviewException = new InvalidOperationException("sensitive redis detail")
        };
        var middleware = CreateMiddleware(
            _ => Task.CompletedTask,
            new RedisUISettings { DataProvider = provider });

        var context = CreateContext("/redis/value?key=users%3A1");

        await middleware.InvokeAsync(context);

        var body = await ReadBodyAsync(context);
        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        Assert.Equal("RedisUI request failed.", body);
        Assert.DoesNotContain("sensitive redis detail", body);
    }

    [Fact]
    public async Task InvokeAsync_DoesNotExposeExceptionMessage_ForMutationFailure()
    {
        var provider = new FakeRedisUIDataProvider
        {
            DeleteException = new InvalidOperationException("sensitive redis detail")
        };
        var middleware = CreateMiddleware(
            _ => Task.CompletedTask,
            new RedisUISettings { DataProvider = provider });

        var context = CreateContext("/redis", method: "POST");
        SetJsonBody(context, """{"DelKey":"users:1"}""");
        context.Request.Headers["Cookie"] = "RedisUI.AntiForgery=test-token";
        context.Request.Headers["X-RedisUI-CSRF"] = "test-token";

        await middleware.InvokeAsync(context);

        var body = await ReadBodyAsync(context);
        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        Assert.Equal("RedisUI request failed.", body);
        Assert.DoesNotContain("sensitive redis detail", body);
    }

    [Fact]
    public async Task InvokeAsync_LimitsRenderedKeys_ToRequestedPageSize()
    {
        var provider = new FakeRedisUIDataProvider
        {
            KeyPage = new KeyPageModel
            {
                NextCursor = 1,
                Keys = Enumerable.Range(0, 13)
                    .Select(index => new KeyModel
                    {
                        Name = "key:" + index,
                        KeyType = "String",
                        Value = string.Empty,
                        Badge = "light"
                    })
                    .ToList()
            }
        };
        var middleware = CreateMiddleware(
            _ => Task.CompletedTask,
            new RedisUISettings { DataProvider = provider });

        var context = CreateContext("/redis?size=10");

        await middleware.InvokeAsync(context);

        var html = await ReadBodyAsync(context);
        Assert.Equal(10, CountOccurrences(html, @"class=""redis-row"""));
        Assert.DoesNotContain("key:10", html);
    }

    [Fact]
    public async Task InvokeAsync_PassesPageOffset_ToKeyPageProvider()
    {
        var provider = new FakeRedisUIDataProvider();
        var middleware = CreateMiddleware(
            _ => Task.CompletedTask,
            new RedisUISettings { DataProvider = provider });

        var context = CreateContext("/redis?page=123&offset=10&size=10");

        await middleware.InvokeAsync(context);

        Assert.Equal(123, provider.LastKeyPageCursor);
        Assert.Equal(10, provider.LastKeyPageOffset);
    }

    [Fact]
    public async Task InvokeAsync_RendersNextPageOffset_InMainPage()
    {
        var provider = new FakeRedisUIDataProvider
        {
            KeyPage = new KeyPageModel
            {
                NextCursor = 0,
                NextPageOffset = 10,
                Keys =
                [
                    new KeyModel
                    {
                        Name = "users:1",
                        KeyType = "String",
                        Value = string.Empty,
                        Badge = "light"
                    }
                ]
            }
        };
        var middleware = CreateMiddleware(
            _ => Task.CompletedTask,
            new RedisUISettings { DataProvider = provider });

        var context = CreateContext("/redis");

        await middleware.InvokeAsync(context);

        var html = await ReadBodyAsync(context);
        Assert.Contains("\"nextPageOffset\":10", html);
        Assert.Contains("\"nextCursor\":\"0\"", html);
    }

    [Fact]
    public async Task InvokeAsync_EncodesKeyContent_InMainPage()
    {
        var provider = new FakeRedisUIDataProvider
        {
            KeyPage = new KeyPageModel
            {
                NextCursor = 0,
                Keys =
                [
                    new KeyModel
                    {
                        Name = "<script>alert('x')</script>",
                        KeyType = "String",
                        Value = "\"</script><img src=x onerror=alert(1)>",
                        Badge = "light"
                    }
                ]
            }
        };

        var middleware = CreateMiddleware(
            _ => Task.CompletedTask,
            new RedisUISettings { DataProvider = provider });

        var context = CreateContext("/redis");

        await middleware.InvokeAsync(context);

        var html = await ReadBodyAsync(context);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.Contains("&lt;script&gt;alert(&#x27;x&#x27;)&lt;/script&gt;", html);
        Assert.DoesNotContain("<script>alert('x')</script>", html);
        Assert.DoesNotContain("\"</script><img src=x onerror=alert(1)>", html);
    }

    [Fact]
    public void Statistics_Build_EncodesDynamicValues()
    {
        var model = new StatisticsVm
        {
            Server = ServerModel.Instance("redis_version:<b>7</b>\r\nredis_mode:standalone\r\ntcp_port:6379"),
            Memory = MemoryModel.Instance("used_memory:1024\r\nused_memory_peak:2048\r\nused_memory_lua:0"),
            Stats = StatsModel.Instance("total_connections_received:1\r\ntotal_commands_processed:2\r\nexpired_keys:3"),
            Keyspaces = [KeyspaceModel.Instance("db0:keys=1,expires=0,avg_ttl=0")],
            AllInfo = new Dictionary<string, string> { ["unsafe"] = "<img src=x onerror=1>" }
        };

        var html = Statistics.Build(model);

        Assert.Contains("&lt;b&gt;7&lt;/b&gt;", html);
        Assert.DoesNotContain("<img src=x onerror=1>", html);
    }

    private static RedisUIMiddleware CreateMiddleware(RequestDelegate next, RedisUISettings settings) =>
        new(next, settings);

    private static DefaultHttpContext CreateContext(string pathAndQuery, string method = "GET")
    {
        var context = new DefaultHttpContext();
        var path = pathAndQuery;
        var query = string.Empty;
        var separatorIndex = pathAndQuery.IndexOf('?');

        if (separatorIndex >= 0)
        {
            path = pathAndQuery[..separatorIndex];
            query = pathAndQuery[separatorIndex..];
        }

        context.Request.Method = method;
        context.Request.Scheme = "https";
        context.Request.Path = path;
        context.Request.QueryString = new QueryString(query);
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static void SetJsonBody(DefaultHttpContext context, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        context.Request.ContentType = "application/json";
        context.Request.Body = new MemoryStream(bytes);
        context.Request.ContentLength = bytes.Length;
    }

    private static async Task<string> ReadBodyAsync(DefaultHttpContext context)
    {
        context.Response.Body.Seek(0, SeekOrigin.Begin);
        using var reader = new StreamReader(context.Response.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
        return await reader.ReadToEndAsync();
    }

    private static int CountOccurrences(string value, string search)
    {
        var count = 0;
        var startIndex = 0;

        while ((startIndex = value.IndexOf(search, startIndex, StringComparison.Ordinal)) >= 0)
        {
            count++;
            startIndex += search.Length;
        }

        return count;
    }

    private sealed class DenyAuthorizationFilter : IRedisAuthorizationFilter
    {
        public bool Authorize(HttpContext context) => false;
    }

    private sealed class FakeRedisUIDataProvider : IRedisUIDataProvider, IRedisUIKeyPageProvider, IRedisUIValuePreviewProvider, IRedisUIEditorProvider, IRedisUIKeyTransferProvider
    {
        public bool? RenameRequested { get; private set; }
        public Task<bool> TransferKeyAsync(int database, string source, string destination, bool rename, CancellationToken cancellationToken = default)
        {
            RenameRequested = rename;
            return Task.FromResult(destination != "occupied");
        }

        public KeyPageModel KeyPage { get; set; } = new()
        {
            NextCursor = 0,
            Keys =
            [
                new KeyModel
                {
                    Name = "users:1",
                    KeyType = "String",
                    Value = "value",
                    Badge = "light"
                }
            ]
        };

        public string DatabaseSize { get; set; } = "1";

        public IReadOnlyList<KeyspaceModel> Keyspaces { get; set; } =
        [
            KeyspaceModel.Instance("db0:keys=1,expires=0,avg_ttl=0")
        ];

        public string? LastDeletedKey { get; private set; }

        public string? LastInsertedKey { get; private set; }

        public string? LastInsertedValue { get; private set; }

        public string? LastExpiryMode { get; private set; }
        public string? LastExpectedValue { get; private set; }
        public bool WriteConflict { get; set; }
        public bool ElementCalled { get; private set; }

        public async Task<bool> WriteStringAsync(int database, string key, string value, string expiryMode, long? ttlSeconds, string? expectedValue, CancellationToken cancellationToken = default)
        {
            LastExpiryMode = expiryMode;
            LastExpectedValue = expectedValue;
            if (WriteConflict) return false;
            await SetStringAsync(database, key, value, cancellationToken);
            return true;
        }

        public Task<bool> EditElementAsync(int database, string key, string type, string action, string selector, string value, string? expectedValue, double score, CancellationToken cancellationToken = default)
        {
            ElementCalled = true;
            return Task.FromResult(!WriteConflict);
        }

        public Exception? DeleteException { get; set; }

        public Exception? PreviewException { get; set; }
        public Exception? PageException { get; set; }

        public KeyValuePreviewModel? Preview { get; set; } = new()
        {
            Name = "users:1",
            KeyType = "String",
            Value = "value",
            ViewerFormat = "text",
            ValueSizeBytes = 5,
            Offset = 0,
            NextOffset = 5,
            Count = 5,
            TotalItems = 5,
            PagingUnit = "bytes",
            PageMode = "offset"
        };

        public int? LastPreviewDatabase { get; private set; }

        public string? LastPreviewKey { get; private set; }

        public long? LastPreviewOffset { get; private set; }

        public int? LastPreviewCount { get; private set; }

        public string? LastPreviewCursor { get; private set; }

        public long? LastKeyPageCursor { get; private set; }

        public int? LastKeyPageOffset { get; private set; }

        public int? LastKeyPageSize { get; private set; }

        public Task DeleteKeyAsync(int database, string key, CancellationToken cancellationToken = default)
        {
            if (DeleteException != null)
            {
                throw DeleteException;
            }

            LastDeletedKey = key;
            return Task.CompletedTask;
        }

        public void Dispose()
        {
        }

        public Task<string> GetDatabaseSizeAsync(int database, CancellationToken cancellationToken = default) =>
            Task.FromResult(DatabaseSize);

        public Task<KeyPageModel> GetKeysAsync(int database, long cursor, int pageSize, string? searchPattern, CancellationToken cancellationToken = default) =>
            Task.FromResult(KeyPage);

        public Task<KeyPageModel> GetKeysAsync(int database, long cursor, int pageSize, int pageOffset, string? searchPattern, CancellationToken cancellationToken = default)
        {
            if (PageException != null) throw PageException;
            LastKeyPageCursor = cursor;
            LastKeyPageOffset = pageOffset;
            LastKeyPageSize = pageSize;
            return Task.FromResult(KeyPage);
        }

        public Task<IReadOnlyList<KeyspaceModel>> GetKeyspacesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Keyspaces);

        public Task<StatisticsVm> GetStatisticsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new StatisticsVm
            {
                Server = ServerModel.Instance("redis_version:7\r\nredis_mode:standalone\r\ntcp_port:6379"),
                Memory = MemoryModel.Instance("used_memory:1024\r\nused_memory_peak:2048\r\nused_memory_lua:0"),
                Stats = StatsModel.Instance("total_connections_received:1\r\ntotal_commands_processed:2\r\nexpired_keys:3"),
                AllInfo = new Dictionary<string, string> { ["role"] = "master" },
                Keyspaces = Keyspaces.ToList()
            });

        public Task SetStringAsync(int database, string key, string value, CancellationToken cancellationToken = default)
        {
            LastInsertedKey = key;
            LastInsertedValue = value;
            return Task.CompletedTask;
        }

        public Task<KeyValuePreviewModel?> GetKeyPreviewAsync(int database, string key, long offset, int count, string? cursor, CancellationToken cancellationToken = default)
        {
            if (PreviewException != null)
            {
                throw PreviewException;
            }

            LastPreviewDatabase = database;
            LastPreviewKey = key;
            LastPreviewOffset = offset;
            LastPreviewCount = count;
            LastPreviewCursor = cursor;
            return Task.FromResult(Preview);
        }

        public Task ListPushAsync(int database, string key, string element, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SetAddAsync(int database, string key, string member, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task HashSetAsync(int database, string key, string field, string value, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SortedSetAddAsync(int database, string key, string member, double score, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task StreamAddAsync(int database, string key, IEnumerable<KeyValuePair<string, string>> fields, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SetExpiryAsync(int database, string key, TimeSpan? expiry, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}

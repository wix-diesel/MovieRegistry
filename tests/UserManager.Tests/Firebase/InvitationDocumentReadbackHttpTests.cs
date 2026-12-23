using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using UserManager.API.Application.DTOs;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.Tests.Firebase;

public sealed partial class AdminUsersHttpTests
{
    private static async Task AssertDocumentReadbackAfterSignInAsync(ApiHost host, HttpClient client, UserDbContext db,
        string uid, Guid userId, string userName, int historyCount)
    {
        var bearer = host.SignInWithoutAppClaims(uid);
        var history = await ReadHistoryAsync();
        Assert.Equal(historyCount, history.Length);

        for (var visit = 0; visit < 2; visit++)
        {
            using var profile = await SendAsync(client, HttpMethod.Get, "/api/v1/users/me", bearer);
            Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
            var user = Assert.IsType<UserDto>(await profile.Content.ReadFromJsonAsync<UserDto>(Ct));
            Assert.Equal((userId, userName), (user.UserId, user.UserName));

            using var statusResponse = await SendAsync(client, HttpMethod.Get, "/api/v1/users/me/documents", bearer);
            Assert.Equal(HttpStatusCode.OK, statusResponse.StatusCode);
            var status = Assert.IsType<UserDocumentStatusDto>(
                await statusResponse.Content.ReadFromJsonAsync<UserDocumentStatusDto>(Ct));
            Assert.Empty(status.RequiredActions);
            Assert.Equal(2, status.Documents.Count);
            foreach (var document in status.Documents)
            {
                using var body = await SendAsync(client, HttpMethod.Get,
                    $"/api/v1/documents/{document.Kind}/versions/{document.CurrentVersion}", bearer);
                Assert.Equal(HttpStatusCode.OK, body.StatusCode);
            }
            bearer = host.SignInWithoutAppClaims(uid);
        }

        Assert.Equal(history, await ReadHistoryAsync());

        Task<RecordedDocumentActionDto[]> ReadHistoryAsync() => db.DocumentActions.AsNoTracking()
            .Where(action => action.UserId == userId)
            .OrderBy(action => action.Kind).ThenBy(action => action.Version)
            .Select(action => new RecordedDocumentActionDto(action.Kind, action.Version, action.Action, action.ActedAt))
            .ToArrayAsync(Ct);
    }
}

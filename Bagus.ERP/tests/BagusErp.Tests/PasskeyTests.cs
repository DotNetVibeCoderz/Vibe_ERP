using System.Text.Json;
using BagusErp.Kernel.Security;

namespace BagusErp.Tests;

/// <summary>Passkeys on the server side. The full ceremony runs in the browser test with Chromium's virtual authenticator.</summary>
public class PasskeyTests(ErpFixture erp) : IClassFixture<ErpFixture>
{
    private const string Origin = "https://erp.example.com";

    [Fact]
    public async Task Options_are_sealed_and_a_forged_or_foreign_ticket_is_refused()
    {
        var keys = erp.Services.GetRequiredService<PasskeyService>();
        var add = await keys.BeginAddAsync(erp.Admin, Origin);
        Assert.Equal("erp.example.com", add.Options.GetProperty("rp").GetProperty("id").GetString());
        Assert.Equal("required", add.Options.GetProperty("authenticatorSelection").GetProperty("residentKey").GetString());
        var answer = JsonDocument.Parse("""{"id":"AA","rawId":"AA","type":"public-key","response":{"attestationObject":"AA","clientDataJSON":"AA"}}""").RootElement;
        // A ticket made for signing in cannot finish adding a key, and a changed ticket opens nothing.
        var signIn = keys.BeginSignIn(Origin);
        await Assert.ThrowsAsync<BagusErp.Abstractions.ValidationException>(() => keys.FinishAddAsync(erp.Admin, Origin, signIn.Ticket, answer, "x"));
        await Assert.ThrowsAsync<BagusErp.Abstractions.ValidationException>(() => keys.FinishAddAsync(erp.Admin, Origin, add.Ticket + "x", answer, "x"));
        // The ticket belongs to the user who asked for it.
        var other = erp.User("someone", null, []);
        other.UserId = Guid.NewGuid();
        await Assert.ThrowsAsync<BagusErp.Abstractions.ValidationException>(() => keys.FinishAddAsync(other, Origin, add.Ticket, answer, "x"));
        await Assert.ThrowsAsync<BagusErp.Abstractions.ForbiddenException>(() => keys.BeginAddAsync(other, Origin));
        // An unknown credential signs nobody in.
        var assertion = JsonDocument.Parse("""{"id":"AQID","rawId":"AQID","type":"public-key","response":{"authenticatorData":"AA","clientDataJSON":"AA","signature":"AA"}}""").RootElement;
        Assert.Null(await keys.FinishSignInAsync(Origin, signIn.Ticket, assertion, "test"));
        Assert.Empty(await keys.ListAsync(erp.Admin));
    }
}

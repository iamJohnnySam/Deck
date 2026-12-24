using Deck.App.Platform;

namespace Deck.App.Tests;

public class CredentialStoreTests
{
    [Fact]
    public void Secret_is_kept_replaced_and_deleted_in_Windows()
    {
        var store = new CredentialStore($"Deck test {Guid.NewGuid():N}");
        try
        {
            Assert.Null(store.Get("a", "token"));
            store.Set("a", "token", "first");
            store.Set("a", "token", "sécond 🔑");
            Assert.Equal("sécond 🔑", store.Get("a", "token"));
            Assert.Null(store.Get("b", "token"));
        }
        finally
        {
            store.Delete("a", "token");
        }

        Assert.Null(store.Get("a", "token"));
        store.Delete("a", "token");
    }
}

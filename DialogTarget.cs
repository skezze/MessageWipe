using TL;
using WTelegram;

namespace MessageWipe;

internal sealed record DialogTarget(string Name, InputPeer Peer, InputChannelBase? Channel, bool Private, bool CanModerate = false)
{
    public async Task DeleteAsync(Client client, bool includeOthers, CancellationToken cancellation)
    {
        if (Private)
        {
            Messages_AffectedHistory affected;
            do
            {
                cancellation.ThrowIfCancellationRequested();
                affected = await client.Messages_DeleteHistory(Peer, revoke: true);
            } while (affected.offset > 0);
            return;
        }

        var offset = 0;
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            var history = await client.Messages_GetHistory(Peer, offset_id: offset, limit: 100);
            var messages = history.Messages;
            if (messages.Length == 0) return;
            var nextOffset = messages.Min(m => m.ID);
            if (nextOffset <= 0 || (offset != 0 && nextOffset >= offset))
                throw new InvalidOperationException(UiText.Localize(
                                    "Telegram вернул повторную страницу истории.", "Telegram returned a duplicate history page."));
            offset = nextOffset;

            var ids = messages.OfType<Message>()
                .Where(m => (includeOthers && CanModerate)
                                    || (m.from_id is PeerUser author && author.user_id == client.UserId))
                .Select(m => m.ID).ToArray();
            if (ids.Length == 0) continue;
            cancellation.ThrowIfCancellationRequested();
            if (Channel is not null) await client.Channels_DeleteMessages(Channel, ids);
            else await client.Messages_DeleteMessages(ids, revoke: true);
        }
    }
}

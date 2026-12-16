import { useState } from 'react';
import { View } from 'react-native';
import { useLocalSearchParams } from 'expo-router';
import { ApiError } from '@mawi-market/api-client';
import {
  getGetConversationQueryKey,
  useGetConversation,
  useMarkSoldInChat,
  useRespondChatOffer,
  useSendChatMessage,
  type ConversationDetailDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t } from '@mawi-market/i18n';
import { useRealtime } from '@mawi-market/realtime';
import { colors } from '@mawi-market/tokens';
import { Body, Button, Card, Field, Screen, Title } from '@mawi-market/ui-native';

export default function ChatRoomMobileScreen() {
  const { id } = useLocalSearchParams<{ id: string }>();
  const [text, setText] = useState('');
  const [offerReais, setOfferReais] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const rt = useRealtime({
    group: id ? { kind: 'chat', id } : null,
    enabled: Boolean(id),
    invalidate: id ? [getGetConversationQueryKey(id)] : [],
  });

  const convQuery = useGetConversation(id ?? '', {
    query: { enabled: Boolean(id), refetchInterval: rt.pollInterval(4_000) },
  });
  const conv = convQuery.data?.status === 200 ? (convQuery.data.data as ConversationDetailDto) : undefined;

  const sendMut = useSendChatMessage();
  const respondMut = useRespondChatOffer();
  const soldMut = useMarkSoldInChat();

  const handleSend = async () => {
    if (!id || !text.trim()) return;
    setError(null);
    try {
      await sendMut.mutateAsync({
        id,
        data: { kind: 'text', body: text.trim(), offerPriceCents: null, locationLabel: null, latitude: null, longitude: null },
      });
      setText('');
      await convQuery.refetch();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : t('common.error'));
    }
  };

  const handleSendOffer = async () => {
    if (!id) return;
    const val = Number(offerReais.trim().replace(',', '.'));
    if (!Number.isFinite(val) || val <= 0) return;
    setError(null);
    try {
      await sendMut.mutateAsync({
        id,
        data: { kind: 'offer', body: null, offerPriceCents: Math.round(val * 100), locationLabel: null, latitude: null, longitude: null },
      });
      setOfferReais('');
      await convQuery.refetch();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : t('common.error'));
    }
  };

  if (convQuery.isLoading) {
    return (
      <Screen>
        <Body muted>{t('common.loading')}</Body>
      </Screen>
    );
  }

  if (!conv) {
    return (
      <Screen>
        <Body>{t('common.error')}</Body>
      </Screen>
    );
  }

  const myAccountId = conv.amSeller ? conv.sellerAccountId : conv.buyerAccountId;

  return (
    <Screen>
      <Title>{conv.listingTitle}</Title>
      {rt.connected ? <Body muted>{t('chat.realtimeLive')}</Body> : null}
      {error ? <Body>{error}</Body> : null}
      {notice ? <Body>{notice}</Body> : null}

      {conv.amSeller ? (
        <Button
          label={t('chat.markSoldBtn')}
          variant="outline"
          disabled={soldMut.isPending}
          onPress={() => {
            void (async () => {
              try {
                await soldMut.mutateAsync({ id: conv.id });
                setNotice(t('chat.markSoldDone'));
                await convQuery.refetch();
              } catch (err) {
                setError(err instanceof ApiError ? err.message : t('common.error'));
              }
            })();
          }}
        />
      ) : null}

      {conv.messages.map((m) => {
        const isMine = m.senderAccountId === myAccountId;
        return (
          <Card key={m.id} accent={isMine ? colors.vertical.classifieds : colors.surface.border}>
            {m.kind === 'offer' && m.offerPriceCents != null ? (
              <Body>{`${t('chat.offerTitle')}: ${formatCents(m.offerPriceCents)}`}</Body>
            ) : null}
            {m.body ? <Body>{m.body}</Body> : null}
            {m.safetyAlerts.map((a) => (
              <Body key={a.code} muted>
                {`${t('chat.safetyPrefix')} ${a.message}`}
              </Body>
            ))}
            {m.kind === 'offer' && m.offerStatus === 'pending' && !isMine ? (
              <View style={{ flexDirection: 'row', gap: 8, marginTop: 6 }}>
                <Button
                  label={t('chat.offerAcceptBtn')}
                  onPress={() => {
                    void (async () => {
                      await respondMut.mutateAsync({ id: conv.id, messageId: m.id, data: { accept: true } });
                      await convQuery.refetch();
                    })();
                  }}
                />
                <Button
                  label={t('chat.offerRejectBtn')}
                  variant="outline"
                  onPress={() => {
                    void (async () => {
                      await respondMut.mutateAsync({ id: conv.id, messageId: m.id, data: { accept: false } });
                      await convQuery.refetch();
                    })();
                  }}
                />
              </View>
            ) : null}
          </Card>
        );
      })}

      {!conv.isBlocked ? (
        <Card>
          <Field
            label={t('chat.messagePlaceholder')}
            value={text}
            onChangeText={setText}
            testID="mobile-chat-input"
          />
          <Button
            label={t('chat.sendBtn')}
            disabled={sendMut.isPending || !text.trim()}
            onPress={() => void handleSend()}
            testID="mobile-chat-send"
          />

          <Field
            label={t('chat.offerPriceLabel')}
            value={offerReais}
            onChangeText={setOfferReais}
            keyboardType="numeric"
          />
          <Button
            label={t('chat.offerSendBtn')}
            variant="outline"
            disabled={sendMut.isPending || !offerReais.trim()}
            onPress={() => void handleSendOffer()}
          />
        </Card>
      ) : (
        <Body muted>{t('chat.blockedNotice')}</Body>
      )}
    </Screen>
  );
}

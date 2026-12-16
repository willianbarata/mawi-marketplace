import { router } from 'expo-router';
import { useListMyConversations, type ConversationSummaryDto } from '@mawi-market/api-client/generated';
import { t } from '@mawi-market/i18n';
import { colors } from '@mawi-market/tokens';
import { Body, Button, Card, Screen, Title } from '@mawi-market/ui-native';
import { useAuth } from '../src/auth';

export default function MessagesInboxMobileScreen() {
  const { status } = useAuth();
  const query = useListMyConversations({ query: { enabled: status === 'signedIn', refetchInterval: 10_000 } });
  const conversations = query.data?.status === 200 ? (query.data.data as ConversationSummaryDto[]) : [];

  if (status !== 'signedIn') {
    return (
      <Screen>
        <Card>
          <Body>{t('chat.loginToChat')}</Body>
          <Button label={t('auth.signIn')} onPress={() => router.push('/login')} />
        </Card>
      </Screen>
    );
  }

  return (
    <Screen>
      <Title>{t('chat.inboxTitle')}</Title>
      {query.isLoading ? <Body muted>{t('common.loading')}</Body> : null}
      {!query.isLoading && conversations.length === 0 ? <Body muted>{t('chat.inboxEmpty')}</Body> : null}

      {conversations.map((conv) => (
        <Card key={conv.id} accent={colors.vertical.classifieds} testID="mobile-chat-item">
          <Body>{conv.listingTitle}</Body>
          <Body muted>{`${conv.otherPartyName || t('classifieds.sellerAnonymous')} · ${conv.lastMessagePreview ?? ''}`}</Body>
          {conv.unreadCount > 0 ? (
            <Body>{t('chat.unreadBadge', { count: String(conv.unreadCount) })}</Body>
          ) : null}
          <Button label={t('chat.nav')} variant="outline" onPress={() => router.push(`/messages/${conv.id}`)} />
        </Card>
      ))}
    </Screen>
  );
}

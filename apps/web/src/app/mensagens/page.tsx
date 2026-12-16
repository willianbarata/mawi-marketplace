'use client';

import Link from 'next/link';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardActionArea from '@mui/material/CardActionArea';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Container from '@mui/material/Container';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import {
  getListMyConversationsQueryKey,
  useDeleteConversation,
  useListMyConversations,
  type ConversationSummaryDto,
} from '@mawi-market/api-client/generated';
import { t } from '@mawi-market/i18n';
import { useWebSession } from '../WebSession';

export default function ChatInboxPage() {
  const { status } = useWebSession();
  const queryClient = useQueryClient();
  const query = useListMyConversations({
    query: { enabled: status === 'signedIn', refetchInterval: 10_000 },
  });
  const deleteMut = useDeleteConversation();
  const items = query.data?.status === 200 ? (query.data.data as ConversationSummaryDto[]) : [];

  if (status === 'loading') return null;

  if (status !== 'signedIn') {
    return (
      <Container maxWidth="sm" sx={{ py: 5 }}>
        <Card variant="outlined">
          <CardContent>
            <Stack spacing={2}>
              <Typography variant="h5" fontWeight={800}>
                {t('chat.inboxTitle')}
              </Typography>
              <Typography color="text.secondary">{t('chat.loginToChat')}</Typography>
              <Button component={Link} href="/entrar?next=/mensagens" variant="contained">
                {t('web.nav.signIn')}
              </Button>
            </Stack>
          </CardContent>
        </Card>
      </Container>
    );
  }

  return (
    <Container maxWidth="md" sx={{ py: { xs: 3, md: 5 } }}>
      <Stack spacing={3}>
        <Typography variant="h4" component="h1" fontWeight={800}>
          {t('chat.inboxTitle')}
        </Typography>

        {items.length === 0 ? (
          <Card variant="outlined">
            <CardContent>
              <Typography color="text.secondary">{t('chat.inboxEmpty')}</Typography>
            </CardContent>
          </Card>
        ) : (
          <Stack spacing={1.5}>
            {items.map((c) => (
              <Card key={c.id} variant="outlined" data-testid="chat-inbox-item">
                <Stack direction="row" alignItems="center" justifyContent="space-between">
                  <CardActionArea component={Link} href={`/mensagens/${c.id}`} sx={{ flex: 1 }}>
                    <CardContent>
                      <Stack spacing={0.5}>
                        <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
                          <Typography variant="subtitle1" fontWeight={700}>
                            {c.listingTitle}
                          </Typography>
                          <Chip size="small" label={c.otherPartyName} variant="outlined" />
                          {c.unreadCount > 0 && (
                            <Chip size="small" color="primary" label={t('chat.unreadBadge', { count: c.unreadCount })} />
                          )}
                          {c.isBlocked && <Chip size="small" color="error" label={t('chat.blockedBadge')} />}
                        </Stack>
                        {c.lastMessagePreview && (
                          <Typography variant="body2" color="text.secondary" noWrap>
                            {c.lastMessagePreview}
                          </Typography>
                        )}
                      </Stack>
                    </CardContent>
                  </CardActionArea>
                  <Box sx={{ pr: 1.5 }}>
                    <Button
                      size="small"
                      color="error"
                      onClick={() =>
                        void deleteMut
                          .mutateAsync({ id: c.id })
                          .then(() => queryClient.invalidateQueries({ queryKey: getListMyConversationsQueryKey() }))
                      }
                      data-testid="chat-delete-for-me"
                    >
                      {t('chat.deleteForMeBtn')}
                    </Button>
                  </Box>
                </Stack>
              </Card>
            ))}
          </Stack>
        )}
      </Stack>
    </Container>
  );
}

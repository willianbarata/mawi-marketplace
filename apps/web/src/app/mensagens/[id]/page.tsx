'use client';

import { use, useEffect, useState } from 'react';
import Link from 'next/link';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Container from '@mui/material/Container';
import Divider from '@mui/material/Divider';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  getGetConversationQueryKey,
  getListMyConversationsQueryKey,
  useBlockConversation,
  useCreateTrustReport,
  useGetConversation,
  useMarkConversationRead,
  useMarkSoldInChat,
  useRespondChatOffer,
  useSendChatMessage,
  useUnblockConversation,
  type ConversationDetailDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t } from '@mawi-market/i18n';
import { useRealtime } from '@mawi-market/realtime';
import { colors } from '@mawi-market/tokens';
import { useWebSession } from '../../WebSession';

function parseReaisToCents(raw: string): number | null {
  const clean = raw.trim().replace(/\./g, '').replace(',', '.');
  if (!clean) return null;
  const n = Number(clean);
  if (!Number.isFinite(n) || n <= 0) return null;
  return Math.round(n * 100);
}

export default function ChatThreadPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = use(params);
  const { status } = useWebSession();
  const queryClient = useQueryClient();

  const rt = useRealtime({
    group: status === 'signedIn' ? { kind: 'chat', id } : null,
    enabled: status === 'signedIn',
    invalidate: [getGetConversationQueryKey(id), getListMyConversationsQueryKey()],
  });

  const query = useGetConversation(id, {
    query: {
      enabled: status === 'signedIn',
      refetchInterval: rt.pollInterval(4_000),
    },
  });

  const sendMut = useSendChatMessage();
  const respondOfferMut = useRespondChatOffer();
  const readMut = useMarkConversationRead();
  const blockMut = useBlockConversation();
  const unblockMut = useUnblockConversation();
  const markSoldMut = useMarkSoldInChat();
  const reportMut = useCreateTrustReport();

  const [text, setText] = useState('');
  const [offerPrice, setOfferPrice] = useState('');
  const [offerNote, setOfferNote] = useState('');
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const conv = query.data?.status === 200 ? (query.data.data as ConversationDetailDto) : null;

  useEffect(() => {
    if (conv && status === 'signedIn') {
      void readMut.mutateAsync({ id: conv.id }).catch(() => undefined);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [conv?.id, conv?.messages.length, status]);

  if (status === 'loading') return null;

  if (status !== 'signedIn') {
    return (
      <Container maxWidth="sm" sx={{ py: 5 }}>
        <Card variant="outlined">
          <CardContent>
            <Stack spacing={2}>
              <Typography color="text.secondary">{t('chat.loginToChat')}</Typography>
              <Button component={Link} href={`/entrar?next=${encodeURIComponent(`/mensagens/${id}`)}`} variant="contained">
                {t('web.nav.signIn')}
              </Button>
            </Stack>
          </CardContent>
        </Card>
      </Container>
    );
  }

  const refresh = () => {
    void queryClient.invalidateQueries({ queryKey: getGetConversationQueryKey(id) });
    void queryClient.invalidateQueries({ queryKey: getListMyConversationsQueryKey() });
  };

  const run = async (fn: () => Promise<unknown>, okMsg?: string) => {
    setError(null);
    setNotice(null);
    try {
      await fn();
      if (okMsg) setNotice(okMsg);
      refresh();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));
    }
  };

  const sendText = async (body: string) => {
    if (!body.trim()) return;
    await run(async () => {
      await sendMut.mutateAsync({
        id,
        data: {
          kind: 'text',
          body: body.trim(),
          locationLabel: null,
          latitude: null,
          longitude: null,
          offerPriceCents: null,
        },
      });
      setText('');
    });
  };

  const sendOffer = async () => {
    const cents = parseReaisToCents(offerPrice);
    if (!cents) return;
    await run(async () => {
      await sendMut.mutateAsync({
        id,
        data: {
          kind: 'offer',
          body: offerNote.trim() || null,
          locationLabel: null,
          latitude: null,
          longitude: null,
          offerPriceCents: cents,
        },
      });
      setOfferPrice('');
      setOfferNote('');
    });
  };

  if (!conv) {
    return (
      <Container maxWidth="md" sx={{ py: 4 }}>
        <Button component={Link} href="/mensagens" size="small">
          ← {t('chat.backToInbox')}
        </Button>
      </Container>
    );
  }

  return (
    <Container maxWidth="md" sx={{ py: { xs: 3, md: 4 } }}>
      <Stack spacing={2.5}>
        <Stack direction="row" justifyContent="space-between" alignItems="center" flexWrap="wrap" gap={1}>
          <Button component={Link} href="/mensagens" size="small">
            ← {t('chat.backToInbox')}
          </Button>
          <Stack direction="row" spacing={1} alignItems="center">
            {rt.connected && <Chip size="small" color="success" label={t('chat.realtimeLive')} />}
            {conv.amSeller && (
              <Button
                size="small"
                variant="outlined"
                color="info"
                onClick={() => void run(() => markSoldMut.mutateAsync({ id }), t('chat.markSoldDone'))}
                data-testid="chat-mark-sold-btn"
              >
                {t('chat.markSoldBtn')}
              </Button>
            )}
            {conv.isBlocked ? (
              conv.blockedByMe && (
                <Button size="small" onClick={() => void run(() => unblockMut.mutateAsync({ id }))}>
                  {t('chat.unblockBtn')}
                </Button>
              )
            ) : (
              <Button size="small" color="error" onClick={() => void run(() => blockMut.mutateAsync({ id }))}>
                {t('chat.blockBtn')}
              </Button>
            )}
          </Stack>
        </Stack>

        <Card variant="outlined">
          <CardContent>
            <Stack spacing={0.5}>
              <Typography variant="h6" fontWeight={800} component={Link} href={`/desapega/${conv.listingSlug}`} sx={{ textDecoration: 'none', color: 'inherit' }}>
                {conv.listingTitle}
              </Typography>
              <Typography variant="body2" color="text.secondary">
                {conv.otherPartyName}
              </Typography>
            </Stack>
          </CardContent>
        </Card>

        {error && <Alert severity="error">{error}</Alert>}
        {notice && <Alert severity="success" data-testid="chat-notice">{notice}</Alert>}
        {conv.isBlocked && <Alert severity="warning">{t('chat.blockedNotice')}</Alert>}

        <Card variant="outlined">
          <CardContent>
            <Stack spacing={1.5} data-testid="chat-messages">
              {conv.messages.map((m) => {
                const isMine = conv.amSeller ? m.senderAccountId === conv.sellerAccountId : m.senderAccountId === conv.buyerAccountId;
                return (
                  <Box
                    key={m.id}
                    data-testid="chat-message"
                    sx={{
                      alignSelf: m.kind === 'system' ? 'center' : isMine ? 'flex-end' : 'flex-start',
                      maxWidth: '85%',
                      p: 1.5,
                      borderRadius: 2,
                      bgcolor: m.kind === 'system' ? colors.surface.muted : colors.surface.paper,
                      border: 1,
                      borderColor: colors.surface.border,
                    }}
                  >
                    <Stack spacing={1}>
                      {m.kind === 'offer' && m.offerPriceCents != null && (
                        <Stack spacing={0.75} data-testid="chat-offer-bubble">
                          <Stack direction="row" spacing={1} alignItems="center">
                            <Typography variant="h6" fontWeight={800} color="primary">
                              {formatCents(m.offerPriceCents)}
                            </Typography>
                            <Chip
                              size="small"
                              color={
                                m.offerStatus === 'accepted'
                                  ? 'success'
                                  : m.offerStatus === 'rejected'
                                    ? 'error'
                                    : 'warning'
                              }
                              label={
                                m.offerStatus === 'accepted'
                                  ? t('chat.offerBadgeAccepted')
                                  : m.offerStatus === 'rejected'
                                    ? t('chat.offerBadgeRejected')
                                    : t('chat.offerBadgePending')
                              }
                              data-testid="chat-offer-status"
                            />
                          </Stack>
                          {m.body && <Typography variant="body2">{m.body}</Typography>}
                          {conv.amSeller && m.offerStatus === 'pending' && (
                            <Stack direction="row" spacing={1}>
                              <Button
                                size="small"
                                variant="contained"
                                color="success"
                                onClick={() =>
                                  void run(() =>
                                    respondOfferMut.mutateAsync({ id, messageId: m.id, data: { accept: true } }),
                                  )
                                }
                                data-testid="chat-offer-accept"
                              >
                                {t('chat.offerAcceptBtn')}
                              </Button>
                              <Button
                                size="small"
                                color="error"
                                onClick={() =>
                                  void run(() =>
                                    respondOfferMut.mutateAsync({ id, messageId: m.id, data: { accept: false } }),
                                  )
                                }
                                data-testid="chat-offer-reject"
                              >
                                {t('chat.offerRejectBtn')}
                              </Button>
                            </Stack>
                          )}
                        </Stack>
                      )}

                      {m.kind !== 'offer' && m.body && <Typography variant="body1">{m.body}</Typography>}

                      {m.safetyAlerts && m.safetyAlerts.length > 0 && (
                        <Stack spacing={0.5} data-testid="chat-safety-alert">
                          {m.safetyAlerts.map((a) => (
                            <Alert key={a.code} severity={a.severity === 'high' ? 'warning' : 'info'} variant="outlined">
                              {`${t('chat.safetyPrefix')} ${a.message}`}
                            </Alert>
                          ))}
                        </Stack>
                      )}

                      {!isMine && m.kind !== 'system' && (
                        <Box>
                          <Button
                            size="small"
                            color="error"
                            onClick={() =>
                              void run(
                                () =>
                                  reportMut.mutateAsync({
                                    data: { targetType: 'message', targetId: m.id, reason: 'scam', details: m.body ?? null },
                                  }),
                                t('chat.reportedMsgNotice'),
                              )
                            }
                          >
                            {t('chat.reportMsgBtn')}
                          </Button>
                        </Box>
                      )}
                    </Stack>
                  </Box>
                );
              })}
            </Stack>
          </CardContent>
        </Card>

        {!conv.isBlocked && (
          <Stack spacing={2}>
            {conv.quickReplies.length > 0 && (
              <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
                {conv.quickReplies.map((qr) => (
                  <Chip key={qr} label={qr} clickable variant="outlined" onClick={() => void sendText(qr)} />
                ))}
              </Stack>
            )}

            <Stack direction="row" spacing={1}>
              <TextField
                fullWidth
                size="small"
                placeholder={t('chat.messagePlaceholder')}
                value={text}
                onChange={(e) => setText(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === 'Enter' && !e.shiftKey) {
                    e.preventDefault();
                    void sendText(text);
                  }
                }}
                inputProps={{ 'data-testid': 'chat-input' }}
              />
              <Button
                variant="contained"
                disabled={!text.trim() || sendMut.isPending}
                onClick={() => void sendText(text)}
                data-testid="chat-send-btn"
              >
                {t('chat.sendBtn')}
              </Button>
            </Stack>

            {!conv.amSeller && (
              <Card variant="outlined">
                <CardContent>
                  <Stack spacing={1.5}>
                    <Typography variant="subtitle2" fontWeight={700}>
                      {t('chat.offerTitle')}
                    </Typography>
                    <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1}>
                      <TextField
                        size="small"
                        label={t('chat.offerPriceLabel')}
                        value={offerPrice}
                        onChange={(e) => setOfferPrice(e.target.value)}
                        sx={{ width: { xs: '100%', sm: 180 } }}
                        inputProps={{ 'data-testid': 'chat-offer-price' }}
                      />
                      <TextField
                        size="small"
                        fullWidth
                        label={t('chat.offerNoteLabel')}
                        value={offerNote}
                        onChange={(e) => setOfferNote(e.target.value)}
                        inputProps={{ 'data-testid': 'chat-offer-note' }}
                      />
                      <Button
                        variant="outlined"
                        disabled={!parseReaisToCents(offerPrice) || sendMut.isPending}
                        onClick={() => void sendOffer()}
                        data-testid="chat-offer-send-btn"
                      >
                        {t('chat.offerSendBtn')}
                      </Button>
                    </Stack>
                  </Stack>
                </CardContent>
              </Card>
            )}
          </Stack>
        )}
        <Divider />
      </Stack>
    </Container>
  );
}

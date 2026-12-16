import { useEffect, useRef, useState } from 'react';
import { View } from 'react-native';
import { router, useLocalSearchParams } from 'expo-router';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError, marketFetch } from '@mawi-market/api-client';
import {
  answerSubstitution,
  cancelMyOrder,
  getGetMyOrderQueryKey,
  getGetMyOrderReturnQueryKey,
  getGetMySupportTicketQueryKey,
  getGetOrderTrackingQueryKey,
  getGetPaymentQueryKey,
  getListMyOrderReviewsQueryKey,
  getListMySupportTicketsQueryKey,
  markReturnSent,
  openOrderSupportTicket,
  postCustomerSupportMessage,
  reorder,
  requestReturn,
  startPayment,
  submitOrderReview,
  useGetMyOrder,
  useGetMyOrderReturn,
  useGetMySupportTicket,
  useGetOrderTracking,
  useGetPayment,
  useListMyOrderReviews,
  useListMySupportTickets,
  type OrderDto,
  type PaymentDto,
  type ReturnDto,
  type ReviewDto,
  type SupportTicketDto,
  type SupportTicketSummaryDto,
  type TrackingDto,
} from '@mawi-market/api-client/generated';
import { formatCents, parseToCents } from '@mawi-market/domain-ts';
import { colors } from '@mawi-market/tokens';
import { t, type MessageKey } from '@mawi-market/i18n';
import { useRealtime } from '@mawi-market/realtime';
import { Body, Button, Card, Field, Screen, Title } from '@mawi-market/ui-native';
import { TrackingMap } from '../../src/TrackingMap';

const STORE_TAGS = ['chegou_quente', 'embalagem_boa', 'demorou', 'otimo_atendimento', 'bem_servido', 'item_errado'] as const;
const SUPPORT_REASONS = ['item_missing', 'wrong_item', 'late_delivery', 'not_delivered', 'quality_issue', 'charge_issue', 'other'] as const;

const k = (key: string) => key as MessageKey;
const time = (iso: string | null | undefined) => (iso ? new Date(iso).toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' }) : '');
const message = (e: unknown) => (e instanceof ApiError ? e.message : t('common.error'));

type LivePosition = { latitude: number; longitude: number; at: string };

/** Acompanhamento do pedido (SPEC-ORD-001 §6.5 + SPEC-RT-001): tempo real via SignalR com fallback por polling. */
export default function OrderScreen() {
  const { id, priceChanged } = useLocalSearchParams<{ id: string; priceChanged?: string }>();
  const [livePos, setLivePos] = useState<LivePosition | null>(null);
  const rt = useRealtime({
    group: id ? { kind: 'order', id } : null,
    enabled: !!id,
    invalidate: id ? [getGetMyOrderQueryKey(id), getGetPaymentQueryKey(id), getGetOrderTrackingQueryKey(id)] : [],
    onEvent: (event, payload) => {
      if (event === 'delivery.position' && payload && typeof payload === 'object') {
        const p = payload as Partial<LivePosition>;
        if (typeof p.latitude === 'number' && typeof p.longitude === 'number' && typeof p.at === 'string') {
          setLivePos({ latitude: p.latitude, longitude: p.longitude, at: p.at });
        }
      }
    },
  });
  const order = useGetMyOrder(id ?? '', { query: { enabled: !!id, refetchInterval: rt.pollInterval(5_000) } });
  const data = order.data?.data as OrderDto | undefined;
  const online = data?.paymentMethod === 'pix' || data?.paymentMethod === 'card';
  const payment = useGetPayment(id ?? '', { query: { enabled: !!id && online, retry: false, refetchInterval: rt.pollInterval(5_000) } });
  const paymentData = payment.data?.status === 200 ? (payment.data.data as PaymentDto) : undefined;
  const tracking = useGetOrderTracking(id ?? '', { query: { enabled: data?.status === 'out_for_delivery', refetchInterval: rt.pollInterval(10_000) } });
  const trackingData = tracking.data?.status === 200 ? (tracking.data.data as TrackingDto) : undefined;
  const lat = data?.status === 'out_for_delivery' ? (livePos?.latitude ?? trackingData?.latitude ?? null) : null;
  const lng = data?.status === 'out_for_delivery' ? (livePos?.longitude ?? trackingData?.longitude ?? null) : null;
  const positionAt = livePos?.at ?? trackingData?.positionAt ?? null;
  const [error, setError] = useState<string>();

  async function run(action: () => Promise<unknown>) {
    setError(undefined);
    try {
      await action();
      await order.refetch();
      await payment.refetch();
    } catch (e) {
      setError(message(e));
    }
  }

  if (!data) return null;
  return (
    <Screen>
      <Title>{`${data.sellerName} · ${t('orders.number', { number: data.number })}`}</Title>
      <Body>{t(k(`orders.status.${data.status}`))}</Body>
      {priceChanged ? <Body muted>{t('checkout.priceChanged')}</Body> : null}
      {data.promisedAt ? <Body muted>{t('orders.promised', { time: time(data.promisedAt) })}</Body> : null}

      {data.status === 'awaiting_payment' && data.paymentMethod === 'pix' ? (
        <Card accent={colors.vertical.delivery}>
          <Body>{t('checkout.pixTitle')}</Body>
          {paymentData?.pixCode ? (
            <>
              <Body muted>{t('checkout.pixHelp', { time: time(paymentData.expiresAt) })}</Body>
              <Body muted>{paymentData.pixCode}</Body>
              {__DEV__ ? (
                <Button
                  label={t('checkout.pixSimulate')}
                  onPress={() => run(() => marketFetch(`/api/v1/dev/payments/${paymentData.id}/pay`, { method: 'POST' }))}
                  testID="simulate-pix"
                />
              ) : null}
            </>
          ) : (
            <Button label={t('checkout.pixTitle')} onPress={() => run(() => startPayment(data.id, { cardToken: null }))} testID="start-pix" />
          )}
        </Card>
      ) : null}
      {data.status === 'awaiting_payment' && data.paymentMethod === 'card' ? (
        <Card accent={colors.vertical.delivery}>
          {/* Cartão tokenizado pelo PSP (RN-PAY-06). No PSP simulado, tokens de teste. */}
          <Button label={t('checkout.card')} onPress={() => run(() => startPayment(data.id, { cardToken: 'tok_approved' }))} testID="pay-card" />
          {__DEV__ ? <Button label={t('checkout.cardDeclined')} onPress={() => run(() => startPayment(data.id, { cardToken: 'tok_declined' }))} /> : null}
        </Card>
      ) : null}

      {data.deliveryCode && !['delivered', 'cancelled', 'rejected', 'expired'].includes(data.status) ? (
        <Card accent={colors.warning}>
          <Body>{t('myOrders.code', { code: data.deliveryCode })}</Body>
          <Body muted>{t('myOrders.codeHelp')}</Body>
        </Card>
      ) : null}

      {data.substitution ? (
        <Card accent={colors.warning}>
          <Body>{t('myOrders.substitution', { store: data.sellerName, from: data.substitution.originalName, to: data.substitution.replacementName })}</Body>
          <Button label={t('myOrders.acceptSubstitution')} onPress={() => run(() => answerSubstitution(data.id, { accept: true }))} />
          <Button label={t('myOrders.declineSubstitution')} onPress={() => run(() => answerSubstitution(data.id, { accept: false }))} />
        </Card>
      ) : null}

      {lat != null && lng != null ? (
        <Card accent={colors.vertical.delivery}>
          <Body>{`${t('myOrders.tracking')}${trackingData?.courierName ? ` · ${trackingData.courierName}` : ''}`}</Body>
          <TrackingMap latitude={lat} longitude={lng} />
          <Body muted>{t('myOrders.trackingUpdated', { time: time(positionAt) })}</Body>
        </Card>
      ) : null}

      <Card>
        {data.lines.map((line) => (
          <View key={line.id} style={{ flexDirection: 'row', justifyContent: 'space-between', opacity: line.removed ? 0.5 : 1 }}>
            <Body>{`${line.quantity}× ${line.name}${line.secondFlavorName ? ` / ${line.secondFlavorName}` : ''}${line.removed ? ` (${t('orders.removed')})` : ''}`}</Body>
            <Body>{formatCents(line.totalCents)}</Body>
          </View>
        ))}
        <Body muted>{t('orders.deliveryFee', { value: formatCents(data.deliveryFeeCents) })}</Body>
        <Body>{`${t('orders.total', { value: formatCents(data.totalCents) })} · ${t(k(`orders.method.${data.paymentMethod}`))}`}</Body>
        {data.cancelReason ? <Body muted>{data.cancelReason}</Body> : null}
      </Card>

      {data.fulfillmentMode === 'pickup' && data.deliveryCode ? (
        <Card accent={colors.vertical.stores}>
          <Body>{t('market.pickupBadge')}</Body>
          <Title>{t('market.pickupCode', { code: data.deliveryCode })}</Title>
        </Card>
      ) : null}

      {data.status === 'delivered' && data.isRetail ? <OrderReturnCard orderId={data.id} /> : null}
      {data.status === 'delivered' ? <OrderReviewCard orderId={data.id} /> : null}
      <OrderSupportCard orderId={data.id} />

      {data.canCancel ? <Button label={t('myOrders.cancel')} onPress={() => run(() => cancelMyOrder(data.id, { reason: null }))} testID="cancel-order" /> : null}
      {['delivered', 'cancelled', 'rejected', 'expired'].includes(data.status) ? (
        <Button
          label={t('myOrders.reorder')}
          onPress={() =>
            run(async () => {
              await reorder(data.id);
              router.push('/cart');
            })
          }
        />
      ) : null}
      {error ? <Body>{error}</Body> : null}
    </Screen>
  );
}

/** Card "Como foi?" após pedido entregue (SPEC-REV-001 §6.6): nota e comentário para loja e entregador. */
function OrderReviewCard({ orderId }: { orderId: string }) {
  const existing = useListMyOrderReviews(orderId, { query: { enabled: !!orderId, retry: false } });
  const list = (existing.data?.status === 200 ? (existing.data.data as ReviewDto[]) : []) ?? [];
  const storeReview = list.find((r) => r.target === 'store');
  const courierReview = list.find((r) => r.target === 'courier');

  return (
    <Card accent={colors.vertical.delivery} testID="review-card">
      <Body>{t('reviews.howWasIt')}</Body>
      <ReviewForm
        orderId={orderId}
        target="store"
        title={t('reviews.rateStore')}
        initial={storeReview}
        showTags
      />
      <ReviewForm
        orderId={orderId}
        target="courier"
        title={t('reviews.rateCourier')}
        initial={courierReview}
        showTags={false}
      />
    </Card>
  );
}

function ReviewForm({
  orderId,
  target,
  title,
  initial,
  showTags,
}: {
  orderId: string;
  target: 'store' | 'courier';
  title: string;
  initial?: ReviewDto;
  showTags: boolean;
}) {
  const queryClient = useQueryClient();
  const [rating, setRating] = useState(initial?.rating ?? 0);
  const [tags, setTags] = useState<string[]>(initial?.tags ?? []);
  const [comment, setComment] = useState(initial?.comment ?? '');
  const [status, setStatus] = useState<string>();
  const [busy, setBusy] = useState(false);
  const editable = initial ? initial.canEdit : true;

  const syncedKey = useRef<string | undefined>(initial ? `${initial.id}:${initial.editedAt ?? ''}` : undefined);

  useEffect(() => {
    if (!initial) return;
    const key = `${initial.id}:${initial.editedAt ?? ''}`;
    if (syncedKey.current === key) return;
    syncedKey.current = key;
    setRating(initial.rating);
    setTags(initial.tags);
    setComment(initial.comment ?? '');
  }, [initial]);

  const toggleTag = (tag: string) => setTags((cur) => (cur.includes(tag) ? cur.filter((x) => x !== tag) : [...cur, tag]));

  async function save() {
    if (rating < 1) return;
    setBusy(true);
    setStatus(undefined);
    try {
      const resp = await submitOrderReview(orderId, target, {
        rating,
        tags: showTags ? tags : null,
        comment: comment.trim() || null,
      });
      await queryClient.invalidateQueries({ queryKey: getListMyOrderReviewsQueryKey(orderId) });
      const saved = resp.status === 200 ? (resp.data as ReviewDto) : undefined;
      setStatus(saved?.textState === 'in_moderation' ? t('reviews.inModeration') : t('reviews.saved'));
    } catch (e) {
      setStatus(message(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <View style={{ gap: 6, paddingTop: 8 }}>
      <Body>{title}</Body>
      <View style={{ flexDirection: 'row', gap: 6 }}>
        {[1, 2, 3, 4, 5].map((star) => (
          <Button
            key={star}
            label={`${star <= rating ? '★' : '☆'} ${star}`}
            onPress={() => editable && setRating(star)}
            disabled={!editable}
            testID={`${target}-star-${star}`}
          />
        ))}
      </View>
      {showTags && editable ? (
        <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6 }}>
          {STORE_TAGS.map((tag) => (
            <Button
              key={tag}
              label={`${tags.includes(tag) ? '✓ ' : ''}${t(k(`reviews.tags.${tag}`))}`}
              onPress={() => toggleTag(tag)}
              testID={`tag-${tag}`}
            />
          ))}
        </View>
      ) : null}
      {editable ? (
        <>
          <Field label={t('reviews.comment')} value={comment} onChangeText={setComment} testID={`${target}-review-comment`} />
          <Button
            label={initial ? t('reviews.update') : t('reviews.submit')}
            onPress={() => void save()}
            disabled={busy || rating < 1}
            testID={`submit-${target}-review`}
          />
        </>
      ) : (
        <Body muted>{`${'★'.repeat(rating)}${initial?.comment ? ` · ${initial.comment}` : ''}`}</Body>
      )}
      {initial?.answerText ? <Body muted>{`${t('reviews.storeReply')}: ${initial.answerText}`}</Body> : null}
      {status ? <Body muted testID={`${target}-review-status`}>{status}</Body> : null}
    </View>
  );
}

/** Suporte do pedido (SPEC-SUP-001 §6.6): abrir chamado e trocar mensagens. */
function OrderSupportCard({ orderId }: { orderId: string }) {
  const queryClient = useQueryClient();
  const list = useListMySupportTickets({ orderId }, { query: { enabled: !!orderId, retry: false } });
  const tickets = (list.data?.status === 200 ? (list.data.data as SupportTicketSummaryDto[]) : []) ?? [];
  const latestId = tickets[0]?.id;
  const detail = useGetMySupportTicket(latestId ?? '', { query: { enabled: !!latestId, retry: false } });
  const ticket = detail.data?.status === 200 ? (detail.data.data as SupportTicketDto) : undefined;

  const [showForm, setShowForm] = useState(false);
  const [reason, setReason] = useState<(typeof SUPPORT_REASONS)[number]>('item_missing');
  const [description, setDescription] = useState('');
  const [disputed, setDisputed] = useState('');
  const [reply, setReply] = useState('');
  const [statusMsg, setStatusMsg] = useState<string>();
  const [busy, setBusy] = useState(false);

  async function open() {
    setBusy(true);
    setStatusMsg(undefined);
    try {
      await openOrderSupportTicket(orderId, {
        reason,
        description: description.trim(),
        disputedCents: disputed.trim() ? (parseToCents(disputed) ?? 0) : 0,
      });
      setDescription('');
      setDisputed('');
      setShowForm(false);
      await queryClient.invalidateQueries({ queryKey: getListMySupportTicketsQueryKey({ orderId }) });
      setStatusMsg(t('support.ticketOpened'));
    } catch (e) {
      setStatusMsg(message(e));
    } finally {
      setBusy(false);
    }
  }

  async function sendReply() {
    if (!ticket || !reply.trim()) return;
    setBusy(true);
    setStatusMsg(undefined);
    try {
      await postCustomerSupportMessage(ticket.id, { body: reply.trim() });
      setReply('');
      await queryClient.invalidateQueries({ queryKey: getGetMySupportTicketQueryKey(ticket.id) });
      setStatusMsg(t('support.messageSent'));
    } catch (e) {
      setStatusMsg(message(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card testID="support-card">
      <Body>{t('support.needHelp')}</Body>
      {ticket ? (
        <View style={{ gap: 6, paddingTop: 6 }}>
          <Body muted testID="support-ticket-status">
            {`${t(k(`support.reasons.${ticket.reason}`))} · ${t(k(`support.status.${ticket.status}`))}`}
          </Body>
          {ticket.disputeFrozen ? <Body muted>{t('support.disputeFrozen', { value: formatCents(ticket.disputedCents) })}</Body> : null}
          {ticket.refundedCents > 0 ? <Body>{t('support.refundedTotal', { value: formatCents(ticket.refundedCents) })}</Body> : null}
          {ticket.messages.map((m) => (
            <Body key={m.id} muted={m.authorRole === 'system'}>
              {`${m.authorLabel}: ${m.body}`}
            </Body>
          ))}
          {!['resolved', 'closed'].includes(ticket.status) ? (
            <>
              <Field label={t('support.replyPlaceholder')} value={reply} onChangeText={setReply} testID="support-reply-input" />
              <Button label={t('support.send')} onPress={() => void sendReply()} disabled={busy || !reply.trim()} testID="send-support-message" />
            </>
          ) : null}
        </View>
      ) : showForm ? (
        <View style={{ gap: 6, paddingTop: 6 }}>
          <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6 }}>
            {SUPPORT_REASONS.map((r) => (
              <Button
                key={r}
                label={`${reason === r ? '✓ ' : ''}${t(k(`support.reasons.${r}`))}`}
                onPress={() => setReason(r)}
                testID={`support-reason-${r}`}
              />
            ))}
          </View>
          <Field label={t('support.description')} value={description} onChangeText={setDescription} testID="support-description" />
          <Field label={t('support.disputedAmount')} value={disputed} onChangeText={setDisputed} testID="support-disputed" />
          <Button label={t('support.openTicket')} onPress={() => void open()} disabled={busy || description.trim().length < 10} testID="submit-support-ticket" />
        </View>
      ) : (
        <Button label={t('support.openTicket')} onPress={() => setShowForm(true)} testID="open-support-ticket" />
      )}
      {statusMsg ? <Body muted testID="support-status">{statusMsg}</Body> : null}
    </Card>
  );
}

const RETURN_REASONS = ['regret', 'defect', 'wrong_item'] as const;
const LOGISTICS_MODES = ['drop_off_store', 'store_pickup'] as const;

/** Card de devolução e arrependimento 7 dias no App MAWI (F3-APP-01 / SPEC-MKT-002). */
function OrderReturnCard({ orderId }: { orderId: string }) {
  const queryClient = useQueryClient();
  const retQuery = useGetMyOrderReturn(orderId, { query: { enabled: Boolean(orderId), retry: false } });
  const existing = retQuery.data?.status === 200 ? (retQuery.data.data as ReturnDto) : undefined;

  const [showForm, setShowForm] = useState(false);
  const [reason, setReason] = useState<(typeof RETURN_REASONS)[number]>('regret');
  const [logisticsMode, setLogisticsMode] = useState<(typeof LOGISTICS_MODES)[number]>('drop_off_store');
  const [description, setDescription] = useState('');
  const [busy, setBusy] = useState(false);
  const [statusMsg, setStatusMsg] = useState<string>();

  async function submitReturn() {
    setBusy(true);
    setStatusMsg(undefined);
    try {
      await requestReturn(orderId, {
        reason,
        logisticsMode,
        description: description.trim() || null,
        items: null,
      });
      await queryClient.invalidateQueries({ queryKey: getGetMyOrderReturnQueryKey(orderId) });
      setShowForm(false);
    } catch (e) {
      setStatusMsg(message(e));
    } finally {
      setBusy(false);
    }
  }

  async function markSent() {
    if (!existing) return;
    setBusy(true);
    setStatusMsg(undefined);
    try {
      await markReturnSent(existing.id);
      await queryClient.invalidateQueries({ queryKey: getGetMyOrderReturnQueryKey(orderId) });
    } catch (e) {
      setStatusMsg(message(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card accent={colors.vertical.stores} testID="mobile-return-card">
      <Body>{t('returns.title')}</Body>
      {existing ? (
        <View style={{ gap: 6 }}>
          <Body>{t(k(`returns.status.${existing.status}`))}</Body>
          <Body muted>{t('returns.refundAmount', { value: formatCents(existing.refundAmountCents) })}</Body>
          {existing.reverseInstructions ? (
            <Body muted>{t('returns.storeInstructions', { text: existing.reverseInstructions })}</Body>
          ) : null}
          {existing.status === 'approved' ? (
            <Button label={t('returns.markReturned')} disabled={busy} onPress={() => void markSent()} testID="mobile-mark-returned" />
          ) : null}
          {existing.status === 'refunded' ? (
            <Body>{t('returns.refundedNotice', { value: formatCents(existing.refundAmountCents) })}</Body>
          ) : null}
          {existing.status === 'rejected' && existing.sellerDecisionReason ? (
            <Body muted>{t('returns.rejectedNotice', { reason: existing.sellerDecisionReason })}</Body>
          ) : null}
        </View>
      ) : showForm ? (
        <View style={{ gap: 6 }}>
          <Body muted>{t('returns.requestHelp')}</Body>
          <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6 }}>
            {RETURN_REASONS.map((r) => (
              <Button
                key={r}
                label={`${reason === r ? '✓ ' : ''}${t(k(`returns.reasons.${r}`))}`}
                onPress={() => setReason(r)}
              />
            ))}
          </View>
          <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6 }}>
            {LOGISTICS_MODES.map((m) => (
              <Button
                key={m}
                label={`${logisticsMode === m ? '✓ ' : ''}${t(k(`returns.logisticsModes.${m}`))}`}
                onPress={() => setLogisticsMode(m)}
              />
            ))}
          </View>
          <Field label={t('returns.description')} value={description} onChangeText={setDescription} />
          <Button
            label={t('returns.submit')}
            disabled={busy || (reason !== 'regret' && description.trim().length < 10)}
            onPress={() => void submitReturn()}
            testID="mobile-submit-return"
          />
        </View>
      ) : (
        <Button label={t('returns.submit')} onPress={() => setShowForm(true)} testID="mobile-open-return" />
      )}
      {statusMsg ? <Body muted>{statusMsg}</Body> : null}
    </Card>
  );
}

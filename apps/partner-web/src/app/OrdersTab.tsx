'use client';

import { useEffect, useRef, useState } from 'react';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Checkbox from '@mui/material/Checkbox';
import Chip from '@mui/material/Chip';
import Divider from '@mui/material/Divider';
import FormControlLabel from '@mui/material/FormControlLabel';
import IconButton from '@mui/material/IconButton';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import Tab from '@mui/material/Tab';
import Tabs from '@mui/material/Tabs';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError, openBlob } from '@mawi-market/api-client';
import {
  acceptOrder,
  assignCourier,
  cancelOrderNoCourier,
  fallbackToOwnCourier,
  getDeliveryProofPhoto,
  cancelOrderByStore,
  closeStoreNow,
  confirmOrderPickup,
  getGetSellerOrderMetricsQueryKey,
  getGetStoreHoursQueryKey,
  getListSellerOrdersQueryKey,
  markOrderPreparing,
  markOrderReady,
  pauseStore,
  rejectOrder,
  removeOrderLine,
  reopenStore,
  requestNetworkDispatch,
  resumeStore,
  setStoreHours,
  updateOrderSettings,
  useGetOrderDelivery,
  useGetOrderDispatchStatus,
  useGetOrderSettings,
  useGetSellerOrderMetrics,
  useGetSellerPayouts,
  useGetStoreHours,
  useListCouriers,
  useListSellerOrders,
} from '@mawi-market/api-client/generated';
import type { DayHoursDto, OrderSettingsDto, SellerOrderDto, StoreStatusDto } from '@mawi-market/api-client/generated';
import { formatCents, parseToCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';
import { useRealtime } from '@mawi-market/realtime';

const k = (key: string) => key as MessageKey;
const time = (iso: string | null | undefined) => (iso ? new Date(iso).toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' }) : '');
const messageOf = (error: unknown) => (error instanceof ApiError ? error.message : t('common.error' as MessageKey));
const front = ['owner', 'manager', 'attendant'];

/** Bipe curto para pedido novo (sem arquivo de áudio). */
function beep() {
  try {
    const ctx = new AudioContext();
    const osc = ctx.createOscillator();
    osc.frequency.value = 880;
    osc.connect(ctx.destination);
    osc.start();
    osc.stop(ctx.currentTime + 0.3);
  } catch {
    // navegador sem áudio liberado
  }
}

/** Abrir, pausar e fechar agora (SPEC-SEL-002), no topo das abas de pedidos e horários. */
export function StoreSwitch({ canSwitch }: { canSwitch: boolean }) {
  const queryClient = useQueryClient();
  const hours = useGetStoreHours({ query: { refetchInterval: 30_000 } });
  const [error, setError] = useState<string>();
  const data = hours.data?.status === 200 ? hours.data.data : undefined;
  if (!data) return null;
  const status: StoreStatusDto = data.status;

  async function run(action: () => Promise<unknown>) {
    setError(undefined);
    try {
      await action();
      await queryClient.invalidateQueries({ queryKey: getGetStoreHoursQueryKey() });
    } catch (e) {
      setError(messageOf(e));
    }
  }

  const label =
    status.state === 'paused'
      ? t('storeStatus.pausedUntil', { time: time(status.until) })
      : status.state === 'closed' && status.until
        ? `${t('storeStatus.closed')} · ${t('storeStatus.opensAt', { time: new Date(status.until).toLocaleString('pt-BR', { weekday: 'short', hour: '2-digit', minute: '2-digit' }) })}`
        : t(k(`storeStatus.${status.state}`));

  return (
    <Stack spacing={1} sx={{ mb: 2 }}>
      <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
        <Chip label={label} color={status.state === 'open' ? 'success' : status.state === 'paused' ? 'warning' : 'default'} data-testid="store-state" />
        {canSwitch && status.state === 'paused' && (
          <Button size="small" onClick={() => run(() => resumeStore({ reason: null }))}>
            {t('storeStatus.resume')}
          </Button>
        )}
        {canSwitch && status.state === 'closed_manually' && (
          <Button size="small" onClick={() => run(() => reopenStore({ reason: null }))}>
            {t('storeStatus.reopen')}
          </Button>
        )}
        {canSwitch && status.state === 'open' && (
          <>
            {data.pauseOptions.map((minutes) => (
              <Button key={minutes} size="small" variant="outlined" onClick={() => run(() => pauseStore({ minutes, reason: null }))}>
                {t('storeStatus.pause', { minutes })}
              </Button>
            ))}
            <Button size="small" color="error" variant="outlined" onClick={() => run(() => closeStoreNow({ reason: null }))}>
              {t('storeStatus.closeNow')}
            </Button>
          </>
        )}
      </Stack>
      {error && <Alert severity="error">{error}</Alert>}
    </Stack>
  );
}

/** Fila de pedidos da loja (SPEC-ORD-001 §6.3 + SPEC-RT-001): tempo real via SignalR com fallback por polling e som contínuo até aceitar/recusar. */
export function OrdersTab({ sellerId, myRole }: { sellerId: string; myRole: string }) {
  const [scope, setScope] = useState<'active' | 'done'>('active');
  const [muted, setMuted] = useState(false);
  const rt = useRealtime({
    group: { kind: 'seller', id: sellerId },
    invalidate: [getListSellerOrdersQueryKey(), getGetStoreHoursQueryKey()],
  });
  const orders = useListSellerOrders({ scope }, { query: { refetchInterval: rt.pollInterval(10_000) } });
  const metrics = useGetSellerOrderMetrics({ days: 30 }, { query: { refetchInterval: 60_000 } });
  const metricsData = metrics.data?.status === 200 ? metrics.data.data : undefined;
  const list = orders.data?.data ?? [];
  const hasWaiting = scope === 'active' && list.some((o) => o.status === 'awaiting_acceptance');
  const seen = useRef<Set<string> | null>(null);

  useEffect(() => {
    if (scope !== 'active' || !orders.data) return;
    const waiting = (orders.data.data ?? []).filter((o) => o.status === 'awaiting_acceptance').map((o) => o.id);
    if (seen.current && waiting.some((id) => !seen.current!.has(id))) {
      setMuted(false);
      beep();
    }
    seen.current = new Set(waiting);
  }, [orders.data, scope]);

  // RN-RT-05 / RN-DLV-02: som contínuo enquanto houver pedido aguardando aceite até alguém aceitar/recusar (ou silenciar).
  useEffect(() => {
    if (!hasWaiting || muted) return;
    const timer = setInterval(() => beep(), 4_000);
    return () => clearInterval(timer);
  }, [hasWaiting, muted]);

  return (
    <Stack spacing={2}>
      <Stack direction="row" spacing={1} alignItems="center" justifyContent="space-between" flexWrap="wrap" useFlexGap>
        <StoreSwitch canSwitch={front.includes(myRole)} />
        <Stack direction="row" spacing={1} alignItems="center">
          <Chip
            size="small"
            data-testid="realtime-status"
            color={rt.connected ? 'success' : 'default'}
            variant="outlined"
            label={rt.connected ? t('notifications.live') : t('notifications.polling')}
          />
          {hasWaiting && (
            <Button size="small" variant="outlined" color={muted ? 'inherit' : 'warning'} onClick={() => setMuted((m) => !m)}>
              {muted ? t('notifications.soundOn') : t('notifications.soundMute')}
            </Button>
          )}
        </Stack>
      </Stack>
      <Tabs value={scope} onChange={(_, v: 'active' | 'done') => setScope(v)}>
        <Tab value="active" label={t('orders.active')} />
        <Tab value="done" label={t('orders.done')} />
      </Tabs>
      {metricsData && (
        <Typography variant="caption" color="text.secondary" data-testid="seller-order-metrics">
          {t('returns.metricsSummary', {
            days: metricsData.days,
            total: metricsData.totalOrders,
            expired: metricsData.expiredOrders,
            rejected: metricsData.rejectedOrders,
            rate: metricsData.cancellationRatePercent.toFixed(1),
          })}
        </Typography>
      )}
      {list.length === 0 && <Typography color="text.secondary">{t('orders.empty')}</Typography>}
      {list.map((order) => (
        <OrderCard key={order.id} order={order} myRole={myRole} />
      ))}
      {(myRole === 'owner' || myRole === 'manager') && scope === 'active' && <OrderSettingsCard />}
    </Stack>
  );
}

function OrderCard({ order, myRole }: { order: SellerOrderDto; myRole: string }) {
  const queryClient = useQueryClient();
  const [prep, setPrep] = useState('');
  const [reason, setReason] = useState('');
  const [pickupCode, setPickupCode] = useState('');
  const [error, setError] = useState<string>();
  const isFront = front.includes(myRole);
  const isKitchen = isFront || myRole === 'kitchen';

  async function run(action: () => Promise<unknown>) {
    setError(undefined);
    try {
      await action();
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: getListSellerOrdersQueryKey() }),
        queryClient.invalidateQueries({ queryKey: getGetSellerOrderMetricsQueryKey({ days: 30 }) }),
      ]);
    } catch (e) {
      setError(messageOf(e));
    }
  }

  const open = ['awaiting_acceptance', 'accepted', 'preparing', 'ready'].includes(order.status);
  return (
    <Card variant="outlined" data-testid="seller-order">
      <CardContent>
        <Stack direction="row" justifyContent="space-between" alignItems="center" spacing={1}>
          <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
            <Typography variant="h6" fontWeight={700}>
              {t('orders.number', { number: order.number })}
            </Typography>
            {order.fulfillmentMode === 'pickup' && (
              <Chip size="small" color="info" variant="outlined" label={t('market.pickupBadge')} data-testid="order-pickup-badge" />
            )}
          </Stack>
          <Chip size="small" label={t(k(`orders.status.${order.status}`))} color={order.status === 'awaiting_acceptance' ? 'warning' : 'default'} />
        </Stack>
        {order.partnerFallback && (
          <Alert severity="warning" sx={{ mt: 1 }} data-testid="order-partner-fallback">
            {t('partners.portal.orderFallbackAlert')}
          </Alert>
        )}
        <Typography variant="body2" color="text.secondary">
          {order.customerName ?? ''} {order.customerPhone ? `· ${order.customerPhone}` : ''} · {order.addressText}
          {order.addressReference ? ` (${order.addressReference})` : ''}
        </Typography>
        <Stack sx={{ my: 1 }}>
          {order.lines.map((line) => (
            <Stack key={line.id} direction="row" justifyContent="space-between" alignItems="center">
              <Typography sx={{ textDecoration: line.removed ? 'line-through' : undefined }}>
                {line.quantity}× {line.name}
                {line.secondFlavorName ? ` / ${line.secondFlavorName}` : ''}
                {line.sizeName ? ` (${line.sizeName})` : ''}
                {line.options.length ? ` + ${line.options.join(', ')}` : ''}
                {line.notes ? ` — ${line.notes}` : ''}
              </Typography>
              <Stack direction="row" alignItems="center">
                <Typography variant="body2">{formatCents(line.totalCents)}</Typography>
                {isFront && !line.removed && ['accepted', 'preparing'].includes(order.status) && (
                  <IconButton size="small" aria-label={t('orders.actions.removeLine')} onClick={() => run(() => removeOrderLine(order.id, line.id, { reason: reason || t('orders.actions.removeLine') }))}>
                    ✕
                  </IconButton>
                )}
              </Stack>
            </Stack>
          ))}
        </Stack>
        {order.substitution && <Alert severity="info">{t('orders.substitutionPending', { name: order.substitution.replacementName })}</Alert>}
        <Typography variant="body2">
          {t('orders.subtotal', { value: formatCents(order.subtotalCents) })} · {t('orders.deliveryFee', { value: formatCents(order.deliveryFeeCents) })} ·{' '}
          <b>{t('orders.total', { value: formatCents(order.totalCents) })}</b> · {t(k(`orders.method.${order.paymentMethod}`))}
        </Typography>
        <Typography variant="caption" color="text.secondary">
          {order.status === 'awaiting_acceptance' && t('orders.acceptUntil', { time: time(order.acceptDeadline) })}
          {order.promisedAt && t('orders.promised', { time: time(order.promisedAt) })}
          {order.requiresDeliveryCode && ` · ${t('orders.requiresCode')}`}
          {order.cancelReason && ` · ${order.cancelReason}`}
        </Typography>

        {open && (
          <Stack direction="row" spacing={1} sx={{ mt: 1 }} flexWrap="wrap" useFlexGap alignItems="center">
            {isFront && order.status === 'awaiting_acceptance' && (
              <>
                <TextField size="small" label={t('orders.prepMinutes')} value={prep} onChange={(e) => setPrep(e.target.value)} sx={{ width: 140 }} />
                <Button variant="contained" onClick={() => run(() => acceptOrder(order.id, { prepMinutes: prep ? Number(prep) : null }))}>
                  {t('orders.actions.accept')}
                </Button>
              </>
            )}
            {isKitchen && order.status === 'accepted' && (
              <Button variant="contained" onClick={() => run(() => markOrderPreparing(order.id))}>
                {t('orders.actions.preparing')}
              </Button>
            )}
            {isKitchen && ['accepted', 'preparing'].includes(order.status) && (
              <Button variant="contained" color="success" onClick={() => run(() => markOrderReady(order.id))}>
                {t('orders.actions.ready')}
              </Button>
            )}
            {isFront && (
              <>
                <TextField size="small" label={t('orders.reason')} value={reason} onChange={(e) => setReason(e.target.value)} />
                {order.status === 'awaiting_acceptance' ? (
                  <Button color="error" onClick={() => run(() => rejectOrder(order.id, { reason: reason || null }))}>
                    {t('orders.actions.reject')}
                  </Button>
                ) : (
                  <Button color="error" onClick={() => run(() => cancelOrderByStore(order.id, { reason: reason || null }))}>
                    {t('orders.actions.cancel')}
                  </Button>
                )}
              </>
            )}
          </Stack>
        )}
        {isFront && order.fulfillmentMode === 'pickup' && order.status === 'ready' && (
          <Stack direction="row" spacing={1} sx={{ mt: 1.25 }} alignItems="center" flexWrap="wrap" useFlexGap>
            <TextField
              size="small"
              label={t('returns.pickupConfirmCode')}
              value={pickupCode}
              onChange={(e) => setPickupCode(e.target.value)}
              sx={{ width: 200 }}
              inputProps={{ maxLength: 4, 'data-testid': 'pickup-code-input' }}
            />
            <Button
              variant="contained"
              color="success"
              disabled={pickupCode.trim().length < 4}
              data-testid="confirm-pickup-btn"
              onClick={() => void run(() => confirmOrderPickup(order.id, { code: pickupCode.trim() }))}
            >
              {t('returns.pickupConfirmBtn')}
            </Button>
          </Stack>
        )}
        {isFront && order.fulfillmentMode !== 'pickup' && ['ready', 'out_for_delivery', 'delivered'].includes(order.status) && (
          <CourierPicker orderId={order.id} locked={order.status !== 'ready'} />
        )}
        {error && (
          <Alert severity="error" sx={{ mt: 1 }}>
            {error}
          </Alert>
        )}
      </CardContent>
    </Card>
  );
}

/** Entregador da loja ou Rede MAWI para o pedido pronto (SPEC-DLV-001 + SPEC-LOG-002). */
function CourierPicker({ orderId, locked }: { orderId: string; locked: boolean }) {
  const queryClient = useQueryClient();
  const couriers = useListCouriers();
  const delivery = useGetOrderDelivery(orderId, { query: { retry: false } });
  const dispatch = useGetOrderDispatchStatus(orderId, { query: { retry: false } });
  const [error, setError] = useState<string>();
  const [notice, setNotice] = useState<string>();
  const [busy, setBusy] = useState(false);
  const current = delivery.data?.status === 200 ? delivery.data.data : undefined;
  const job = dispatch.data?.status === 200 ? dispatch.data.data : undefined;
  const list = couriers.data?.data ?? [];

  if (locked)
    return current ? (
      <Stack spacing={0.5}>
        <Typography variant="body2">{t('orders.courierAssigned', { name: current.courierName ?? '' })}</Typography>
        {current.justification && <Typography variant="body2">{t('orders.deliveredWithoutCode', { reason: current.justification })}</Typography>}
        {current.hasProofPhoto && (
          <Button size="small" sx={{ alignSelf: 'flex-start' }} onClick={async () => openBlob((await getDeliveryProofPhoto(orderId)).data as unknown as Blob, 'entrega.jpg')}>
            {t('orders.proofPhoto')}
          </Button>
        )}
      </Stack>
    ) : null;

  const canCallNetwork = !current && (!job || job.status === 'fallback_own_store');

  return (
    <Stack spacing={1} sx={{ mt: 1 }}>
      <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
        {list.length > 0 ? (
          <TextField
            select
            size="small"
            label={t('orders.courier')}
            value={current?.courierAccountId ?? ''}
            sx={{ minWidth: 220 }}
            onChange={async (e) => {
              setError(undefined);
              setNotice(undefined);
              try {
                await assignCourier(orderId, { courierAccountId: e.target.value });
                await delivery.refetch();
              } catch (err) {
                setError(messageOf(err));
              }
            }}
          >
            {list.map((c) => (
              <MenuItem key={c.accountId} value={c.accountId}>
                {c.name ?? c.maskedPhone}
              </MenuItem>
            ))}
          </TextField>
        ) : (
          <Typography variant="body2" color="text.secondary">
            {t('orders.noCouriers')}
          </Typography>
        )}

        {canCallNetwork && (
          <Button
            size="small"
            variant="contained"
            color="secondary"
            disabled={busy}
            data-testid={`call-network-dispatch-btn-${orderId}`}
            onClick={async () => {
              setBusy(true);
              setError(undefined);
              setNotice(undefined);
              try {
                await requestNetworkDispatch(orderId, { requiresLargeVehicle: false });
                setNotice(t('networkDispatch.calledSuccess'));
                await dispatch.refetch();
              } catch (err) {
                setError(messageOf(err));
              } finally {
                setBusy(false);
              }
            }}
          >
            {busy ? t('networkDispatch.calling') : t('networkDispatch.callButton')}
          </Button>
        )}

        {job && (job.status === 'searching' || job.status === 'assigned') && (
          <Chip
            size="small"
            color={job.status === 'assigned' ? 'success' : 'info'}
            data-testid={`network-dispatch-status-${orderId}`}
            label={job.status === 'assigned' ? t('networkDispatch.statusAssigned') : t('networkDispatch.statusSearching')}
          />
        )}
      </Stack>

      {job && job.status === 'no_courier_found' && (
        <Alert severity="warning" data-testid={`network-dispatch-status-${orderId}`}>
          <Stack spacing={1}>
            <Typography variant="body2">{t('networkDispatch.statusNoCourier')}</Typography>
            <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
              <Button
                size="small"
                variant="outlined"
                data-testid="fallback-own-courier-btn"
                onClick={async () => {
                  setError(undefined);
                  try {
                    await fallbackToOwnCourier(orderId);
                    setNotice(t('networkDispatch.fallbackSuccess'));
                    await dispatch.refetch();
                  } catch (err) {
                    setError(messageOf(err));
                  }
                }}
              >
                {t('networkDispatch.fallbackOwnButton')}
              </Button>
              <Button
                size="small"
                variant="outlined"
                color="error"
                data-testid="cancel-no-courier-btn"
                onClick={async () => {
                  setError(undefined);
                  try {
                    await cancelOrderNoCourier(orderId, { reason: null });
                    setNotice(t('networkDispatch.cancelledSuccess'));
                    await dispatch.refetch();
                    await queryClient.invalidateQueries({ queryKey: getListSellerOrdersQueryKey() });
                  } catch (err) {
                    setError(messageOf(err));
                  }
                }}
              >
                {t('networkDispatch.cancelNoCourierButton')}
              </Button>
            </Stack>
          </Stack>
        </Alert>
      )}

      {notice && <Alert severity="success">{notice}</Alert>}
      {error && <Alert severity="error">{error}</Alert>}
    </Stack>
  );
}

function OrderSettingsCard() {
  const settings = useGetOrderSettings();
  const data = settings.data?.status === 200 ? settings.data.data : undefined;
  return data ? <OrderSettingsForm key={JSON.stringify(data)} initial={data} /> : null;
}

function OrderSettingsForm({ initial }: { initial: OrderSettingsDto }) {
  const [minimum, setMinimum] = useState((initial.minimumOrderCents / 100).toFixed(2).replace('.', ','));
  const [cash, setCash] = useState(initial.acceptsCashOnDelivery);
  const [card, setCard] = useState(initial.acceptsCardOnDelivery);
  const [prep, setPrep] = useState(String(initial.defaultPrepMinutes));
  const [message, setMessage] = useState<{ ok: boolean; text: string }>();
  return (
    <Card variant="outlined">
      <CardContent>
        <Typography variant="subtitle1" fontWeight={700} gutterBottom>
          {t('orders.settings')}
        </Typography>
        <Stack direction="row" spacing={2} flexWrap="wrap" useFlexGap alignItems="center">
          <TextField size="small" label={t('orders.minimumOrder')} value={minimum} onChange={(e) => setMinimum(e.target.value)} />
          <TextField size="small" label={t('orders.defaultPrep')} value={prep} onChange={(e) => setPrep(e.target.value)} />
          <FormControlLabel control={<Checkbox checked={cash} onChange={(e) => setCash(e.target.checked)} />} label={t('orders.acceptsCash')} />
          <FormControlLabel control={<Checkbox checked={card} onChange={(e) => setCard(e.target.checked)} />} label={t('orders.acceptsCard')} />
          <Button
            variant="contained"
            onClick={async () => {
              try {
                await updateOrderSettings({ minimumOrderCents: parseToCents(minimum) ?? 0, acceptsCashOnDelivery: cash, acceptsCardOnDelivery: card, defaultPrepMinutes: Number(prep) || 30 });
                setMessage({ ok: true, text: t('orders.settingsSaved') });
              } catch (e) {
                setMessage({ ok: false, text: messageOf(e) });
              }
            }}
          >
            {t('common.save')}
          </Button>
        </Stack>
        {message && (
          <Alert severity={message.ok ? 'success' : 'error'} sx={{ mt: 1 }}>
            {message.text}
          </Alert>
        )}
      </CardContent>
    </Card>
  );
}

const emptyWeek = (): DayHoursDto[] => [0, 1, 2, 3, 4, 5, 6].map((day) => ({ day, shifts: [] }));

/** Horário semanal (SPEC-SEL-002): até 3 turnos por dia, turno pode passar da meia-noite. */
export function HoursTab({ canEdit, myRole }: { canEdit: boolean; myRole: string }) {
  const hours = useGetStoreHours();
  // A mensagem fica aqui: depois de salvar, o formulário é remontado com o horário novo.
  const [message, setMessage] = useState<{ ok: boolean; text: string }>();
  const data = hours.data?.status === 200 ? hours.data.data : undefined;
  if (!data) return null;
  return (
    <Stack spacing={2}>
      <StoreSwitch canSwitch={front.includes(myRole)} />
      <HoursForm key={JSON.stringify(data.hours)} initial={data.hours?.week ?? null} initialExceptions={(data.hours?.exceptions ?? []) as SpecialDay[]} canEdit={canEdit} onMessage={setMessage} />
      {message && <Alert severity={message.ok ? 'success' : 'error'}>{message.text}</Alert>}
    </Stack>
  );
}

type Shift = { opens: string; closes: string };
type SpecialDay = { date: string; shifts: Shift[] };

function HoursForm({
  initial,
  initialExceptions,
  canEdit,
  onMessage: setMessage,
}: {
  initial: DayHoursDto[] | null;
  initialExceptions: SpecialDay[];
  canEdit: boolean;
  onMessage: (message?: { ok: boolean; text: string }) => void;
}) {
  const queryClient = useQueryClient();
  const [week, setWeek] = useState<DayHoursDto[]>(() => emptyWeek().map((d) => initial?.find((x) => x.day === d.day) ?? d));
  const [exceptions, setExceptions] = useState<SpecialDay[]>(initialExceptions);
  const [newDate, setNewDate] = useState('');
  const updateException = (date: string, change: (d: SpecialDay) => SpecialDay) => setExceptions((list) => list.map((d) => (d.date === date ? change(d) : d)));
  const update = (day: number, change: (d: DayHoursDto) => DayHoursDto) => setWeek((w) => w.map((d) => (d.day === day ? change(d) : d)));

  return (
    <Stack spacing={1}>
      <Typography variant="subtitle1" fontWeight={700}>
        {t('storeStatus.hoursTitle')}
      </Typography>
      {!initial && <Alert severity="info">{t('storeStatus.noHours')}</Alert>}
      {week.map((d) => (
        <Stack key={d.day} direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
          <Typography sx={{ width: 90 }}>{t(k(`storeStatus.days.d${d.day}`))}</Typography>
          {d.shifts.length === 0 && <Typography color="text.secondary">{t('storeStatus.closedDay')}</Typography>}
          {d.shifts.map((s, i) => (
            <Stack key={i} direction="row" spacing={0.5} alignItems="center">
              <TextField
                size="small"
                type="time"
                label={t('storeStatus.opens')}
                value={s.opens}
                disabled={!canEdit}
                onChange={(e) => update(d.day, (x) => ({ ...x, shifts: x.shifts.map((y, j) => (j === i ? { ...y, opens: e.target.value } : y)) }))}
              />
              <TextField
                size="small"
                type="time"
                label={t('storeStatus.closes')}
                value={s.closes}
                disabled={!canEdit}
                onChange={(e) => update(d.day, (x) => ({ ...x, shifts: x.shifts.map((y, j) => (j === i ? { ...y, closes: e.target.value } : y)) }))}
              />
              {canEdit && (
                <IconButton size="small" onClick={() => update(d.day, (x) => ({ ...x, shifts: x.shifts.filter((_, j) => j !== i) }))}>
                  ✕
                </IconButton>
              )}
            </Stack>
          ))}
          {canEdit && d.shifts.length < 3 && (
            <Button size="small" onClick={() => update(d.day, (x) => ({ ...x, shifts: [...x.shifts, { opens: '18:00', closes: '23:00' }] }))}>
              {t('storeStatus.addShift')}
            </Button>
          )}
        </Stack>
      ))}
      <Divider />
      <Typography variant="subtitle1" fontWeight={700}>
        {t('storeStatus.exceptionsTitle')}
      </Typography>
      <Typography variant="body2" color="text.secondary">
        {t('storeStatus.exceptionsHelp')}
      </Typography>
      {exceptions.length === 0 && <Typography color="text.secondary">{t('storeStatus.noExceptions')}</Typography>}
      {[...exceptions]
        .sort((a, b) => a.date.localeCompare(b.date))
        .map((d) => (
          <Stack key={d.date} direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap data-testid="special-day">
            <Typography sx={{ width: 110 }}>{new Date(`${d.date}T12:00:00`).toLocaleDateString('pt-BR')}</Typography>
            <FormControlLabel
              control={
                <Checkbox
                  checked={d.shifts.length === 0}
                  disabled={!canEdit}
                  onChange={(e) => updateException(d.date, (x) => ({ ...x, shifts: e.target.checked ? [] : [{ opens: '10:00', closes: '16:00' }] }))}
                />
              }
              label={t('storeStatus.closedAllDay')}
            />
            {d.shifts.map((s, i) => (
              <Stack key={i} direction="row" spacing={0.5}>
                <TextField
                  size="small"
                  type="time"
                  label={t('storeStatus.opens')}
                  value={s.opens}
                  disabled={!canEdit}
                  onChange={(e) => updateException(d.date, (x) => ({ ...x, shifts: x.shifts.map((y, j) => (j === i ? { ...y, opens: e.target.value } : y)) }))}
                />
                <TextField
                  size="small"
                  type="time"
                  label={t('storeStatus.closes')}
                  value={s.closes}
                  disabled={!canEdit}
                  onChange={(e) => updateException(d.date, (x) => ({ ...x, shifts: x.shifts.map((y, j) => (j === i ? { ...y, closes: e.target.value } : y)) }))}
                />
              </Stack>
            ))}
            {canEdit && (
              <IconButton size="small" aria-label={t('common.delete')} onClick={() => setExceptions((list) => list.filter((x) => x.date !== d.date))}>
                ✕
              </IconButton>
            )}
          </Stack>
        ))}
      {canEdit && (
        <Stack direction="row" spacing={1} alignItems="center">
          <TextField
            size="small"
            type="date"
            label={t('storeStatus.exceptionDate')}
            value={newDate}
            onChange={(e) => setNewDate(e.target.value)}
            slotProps={{ inputLabel: { shrink: true } }}
          />
          <Button
            size="small"
            disabled={!newDate || exceptions.some((x) => x.date === newDate)}
            onClick={() => {
              setExceptions((list) => [...list, { date: newDate, shifts: [] }]);
              setNewDate('');
            }}
          >
            {t('storeStatus.addException')}
          </Button>
        </Stack>
      )}
      {canEdit && (
        <Button
          variant="contained"
          sx={{ alignSelf: 'flex-start' }}
          onClick={async () => {
            const openDays = week.filter((d) => d.shifts.length > 0);
            // Só feriados, sem a semana, deixaria a loja fechada todo dia: pede a semana primeiro.
            if (openDays.length === 0 && exceptions.length > 0) {
              setMessage({ ok: false, text: t('storeStatus.exceptionsNeedWeek') });
              return;
            }
            setMessage(undefined);
            try {
              // Semana e datas vazias = "sem horário" (a loja aparece aberta enquanto aprovada).
              await setStoreHours({ hours: openDays.length === 0 ? null : { week: openDays, exceptions } });
              await queryClient.invalidateQueries({ queryKey: getGetStoreHoursQueryKey() });
              setMessage({ ok: true, text: t('storeStatus.saved') });
            } catch (e) {
              setMessage({ ok: false, text: messageOf(e) });
            }
          }}
        >
          {t('common.save')}
        </Button>
      )}
    </Stack>
  );
}

/** Repasses e débitos de comissão (SPEC-PAY-001 §6.3). */
export function PayoutsTab() {
  const payouts = useGetSellerPayouts();
  const data = payouts.data?.status === 200 ? payouts.data.data : undefined;
  if (!data) return null;
  return (
    <Stack spacing={1}>
      <Typography>{t('payouts.received', { value: formatCents(data.receivedNetCents) })}</Typography>
      <Typography>{t('payouts.debit', { value: formatCents(data.pendingDebitCents) })}</Typography>
      <Divider />
      {data.lines.length === 0 && <Typography color="text.secondary">{t('payouts.empty')}</Typography>}
      {data.lines.map((line) => (
        <Typography key={`${line.orderId}-${line.kind}`} variant="body2">
          {new Date(line.at).toLocaleString('pt-BR')} · {line.kind === 'on_delivery' ? t('payouts.onDelivery') : t(k(`orders.method.${line.kind}`))} · {formatCents(line.orderTotalCents)} ·{' '}
          {t('payouts.commission', { value: formatCents(line.commissionCents) })} · {t('payouts.net', { value: formatCents(line.netCents) })}
          {line.refundedCents > 0 && ` · ${t('payouts.refunded', { value: formatCents(line.refundedCents) })}`}
        </Typography>
      ))}
    </Stack>
  );
}

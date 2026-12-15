import { useState } from 'react';
import { ScrollView, View } from 'react-native';
import { router } from 'expo-router';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  acceptOrder,
  assignCourier,
  closeStoreNow,
  getGetStoreHoursQueryKey,
  getListSellerOrdersQueryKey,
  markOrderPreparing,
  markOrderReady,
  pauseStore,
  rejectOrder,
  reopenStore,
  resumeStore,
  useGetStoreHours,
  useListCouriers,
  useListSellerOrders,
  type CourierDto,
  type SellerOrderDto,
  type StoreHoursDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { colors } from '@mawi-market/tokens';
import { t, type MessageKey } from '@mawi-market/i18n';
import { useRealtime } from '@mawi-market/realtime';
import { Body, Button, Card, Screen, Title } from '@mawi-market/ui-native';
import { useSession } from '../src/session';

const k = (key: string) => key as MessageKey;
const time = (iso: string | null | undefined) => (iso ? new Date(iso).toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' }) : '');

/** Fila de pedidos no balcão (SPEC-ORD-001 §6.3 + SPEC-RT-001): tempo real via SignalR com fallback por polling. */
export default function Orders() {
  const { sellerId } = useSession();
  const queryClient = useQueryClient();
  const rt = useRealtime({
    group: sellerId ? { kind: 'seller', id: sellerId } : null,
    enabled: !!sellerId,
    invalidate: [getListSellerOrdersQueryKey(), getGetStoreHoursQueryKey()],
  });
  const hours = useGetStoreHours({ query: { enabled: !!sellerId, refetchInterval: rt.pollInterval(30_000) } });
  const orders = useListSellerOrders({ scope: 'active' }, { query: { enabled: !!sellerId, refetchInterval: rt.pollInterval(10_000) } });
  const couriers = useListCouriers({ query: { enabled: !!sellerId } });
  const [error, setError] = useState<string>();
  const status = (hours.data?.data as StoreHoursDto | undefined)?.status;
  const pauseOptions = (hours.data?.data as StoreHoursDto | undefined)?.pauseOptions ?? [];
  const list = (orders.data?.data as SellerOrderDto[] | undefined) ?? [];
  const team = (couriers.data?.data as CourierDto[] | undefined) ?? [];

  if (!sellerId) {
    return (
      <Screen>
        <Button label={t('catalog.partner.chooseStore')} onPress={() => router.replace('/')} />
      </Screen>
    );
  }

  async function run(action: () => Promise<unknown>) {
    setError(undefined);
    try {
      await action();
      await queryClient.invalidateQueries({ queryKey: getListSellerOrdersQueryKey() });
      await queryClient.invalidateQueries({ queryKey: getGetStoreHoursQueryKey() });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.error'));
    }
  }

  return (
    <Screen>
      <Title>{t('orders.title')}</Title>
      {status ? (
        <Card accent={status.state === 'open' ? colors.vertical.delivery : colors.warning}>
          <Body>{status.state === 'paused' ? t('storeStatus.pausedUntil', { time: time(status.until) }) : t(k(`storeStatus.${status.state}`))}</Body>
          <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6 }}>
            {status.state === 'open'
              ? pauseOptions.map((minutes) => <Button key={minutes} label={t('storeStatus.pause', { minutes })} onPress={() => run(() => pauseStore({ minutes, reason: null }))} />)
              : null}
            {status.state === 'open' ? <Button label={t('storeStatus.closeNow')} onPress={() => run(() => closeStoreNow({ reason: null }))} /> : null}
            {status.state === 'paused' ? <Button label={t('storeStatus.resume')} onPress={() => run(() => resumeStore({ reason: null }))} /> : null}
            {status.state === 'closed_manually' ? <Button label={t('storeStatus.reopen')} onPress={() => run(() => reopenStore({ reason: null }))} /> : null}
          </View>
        </Card>
      ) : null}
      {error ? <Body>{error}</Body> : null}
      {orders.isSuccess && list.length === 0 ? <Body muted>{t('orders.empty')}</Body> : null}
      <ScrollView contentContainerStyle={{ gap: 12 }}>
        {list.map((o) => (
          <Card key={o.id} accent={o.status === 'awaiting_acceptance' ? colors.warning : undefined}>
            <Body>{`${t('orders.number', { number: o.number })} · ${t(k(`orders.status.${o.status}`))}`}</Body>
            {o.lines.map((l) => (
              <Body key={l.id} muted>{`${l.quantity}× ${l.name}${l.secondFlavorName ? ` / ${l.secondFlavorName}` : ''}${l.options.length ? ` + ${l.options.join(', ')}` : ''}${l.removed ? ` (${t('orders.removed')})` : ''}`}</Body>
            ))}
            <Body>{`${t('orders.total', { value: formatCents(o.totalCents) })} · ${t(k(`orders.method.${o.paymentMethod}`))}`}</Body>
            <Body muted>{o.status === 'awaiting_acceptance' ? t('orders.acceptUntil', { time: time(o.acceptDeadline) }) : t('orders.promised', { time: time(o.promisedAt) })}</Body>
            <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6 }}>
              {o.status === 'awaiting_acceptance' ? (
                <>
                  <Button label={t('orders.actions.accept')} onPress={() => run(() => acceptOrder(o.id, { prepMinutes: null }))} testID={`accept-${o.number}`} />
                  <Button label={t('orders.actions.reject')} onPress={() => run(() => rejectOrder(o.id, { reason: null }))} />
                </>
              ) : null}
              {o.status === 'accepted' ? <Button label={t('orders.actions.preparing')} onPress={() => run(() => markOrderPreparing(o.id))} /> : null}
              {o.status === 'accepted' || o.status === 'preparing' ? <Button label={t('orders.actions.ready')} onPress={() => run(() => markOrderReady(o.id))} /> : null}
              {o.status === 'ready'
                ? team.map((c) => (
                    <Button key={c.accountId} label={`${t('orders.courier')}: ${c.name ?? c.maskedPhone ?? ''}`} onPress={() => run(() => assignCourier(o.id, { courierAccountId: c.accountId }))} />
                  ))
                : null}
            </View>
            {o.status === 'ready' && team.length === 0 ? <Body muted>{t('orders.noCouriers')}</Body> : null}
          </Card>
        ))}
      </ScrollView>
      <Button label={t('catalog.partner.title')} onPress={() => router.push('/menu')} />
      <Button label={t('catalog.partner.chooseStore')} onPress={() => router.replace('/')} />
    </Screen>
  );
}

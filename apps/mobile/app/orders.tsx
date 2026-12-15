import { router } from 'expo-router';
import { useGetRepurchaseSuggestions, useListMyOrders, type OrderDto, type RepurchaseDto } from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { colors } from '@mawi-market/tokens';
import { t, type MessageKey } from '@mawi-market/i18n';
import { Body, Card, Row, Screen, Title } from '@mawi-market/ui-native';

const k = (key: string) => key as MessageKey;

/** Meus pedidos (SPEC-ORD-001 §6.5) e lembrete de recompra (RN-DLV1-07). */
export default function Orders() {
  const orders = useListMyOrders({ query: { refetchInterval: 15_000 } });
  const repurchase = useGetRepurchaseSuggestions();
  const list = (orders.data?.data as OrderDto[] | undefined) ?? [];
  const due = ((repurchase.data?.data as RepurchaseDto[] | undefined) ?? []).filter((r) => r.isDue);

  return (
    <Screen>
      <Title>{t('myOrders.title')}</Title>
      {due.map((r) => (
        <Card key={r.sellerId} accent={colors.vertical.delivery}>
          <Body>{t('myOrders.repurchase')}</Body>
          <Row title={r.sellerName} trailing="›" onPress={() => router.push({ pathname: '/order/[id]', params: { id: r.lastOrderId } })} />
        </Card>
      ))}
      {list.length === 0 ? <Body muted>{t('myOrders.empty')}</Body> : null}
      {list.map((o) => (
        <Row
          key={o.id}
          title={`${o.sellerName} · ${t('orders.number', { number: o.number })}`}
          trailing={`${t(k(`orders.status.${o.status}`))} · ${formatCents(o.totalCents)}`}
          onPress={() => router.push({ pathname: '/order/[id]', params: { id: o.id } })}
        />
      ))}
    </Screen>
  );
}

import { ScrollView, Switch, View } from 'react-native';
import { router } from 'expo-router';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import { getGetSellerMenuQueryKey, markItemAvailable, markItemSoldOut, useGetSellerMenu, type SellerMenuDto } from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t } from '@mawi-market/i18n';
import { Body, Button, Card, Screen, Title } from '@mawi-market/ui-native';
import { useState } from 'react';
import { useSession } from '../src/session';

/** "Esgotar item em um toque" (SPEC-CAT-001, CA-CAT-05): qualquer membro da loja, inclusive atendente. */
export default function Menu() {
  const { sellerId } = useSession();
  const queryClient = useQueryClient();
  const menu = useGetSellerMenu({ query: { enabled: !!sellerId, refetchInterval: 30_000 } });
  const [error, setError] = useState<string>();
  const data = menu.data?.data as SellerMenuDto | undefined;

  if (!sellerId) {
    return (
      <Screen>
        <Button label={t('catalog.partner.chooseStore')} onPress={() => router.replace('/')} />
      </Screen>
    );
  }

  async function toggle(id: string, soldOut: boolean) {
    setError(undefined);
    try {
      await (soldOut ? markItemSoldOut(id) : markItemAvailable(id));
      await queryClient.invalidateQueries({ queryKey: getGetSellerMenuQueryKey() });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.error'));
    }
  }

  const listed = (data?.items ?? []).filter((i) => i.status === 'active' || i.status === 'sold_out');
  const sections = [...(data?.sections ?? [])].sort((a, b) => a.position - b.position);

  return (
    <Screen>
      <Title>{t('catalog.partner.title')}</Title>
      <Body muted>{t('catalog.partner.help')}</Body>
      {error ? <Body>{error}</Body> : null}
      {data && listed.length === 0 ? <Body muted>{t('catalog.partner.empty')}</Body> : null}
      <ScrollView contentContainerStyle={{ gap: 12 }}>
        {sections.map((section) => {
          const items = listed.filter((i) => i.sectionId === section.id).sort((a, b) => a.position - b.position);
          if (items.length === 0) return null;
          return (
            <Card key={section.id}>
              <Body>{section.name}</Body>
              {items.map((item) => {
                const soldOut = item.status === 'sold_out';
                return (
                  <View key={item.id} style={{ flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8, paddingVertical: 6 }}>
                    <View style={{ flex: 1 }}>
                      <Body>{item.name}</Body>
                      <Body muted>{`${formatCents(item.priceCents)} · ${t(soldOut ? 'catalog.status.sold_out' : 'catalog.status.active')}`}</Body>
                    </View>
                    <Switch
                      accessibilityLabel={`${t('catalog.soldOut')}: ${item.name}`}
                      testID={`sold-out-${item.id}`}
                      value={soldOut}
                      onValueChange={(value) => void toggle(item.id, value)}
                    />
                  </View>
                );
              })}
            </Card>
          );
        })}
      </ScrollView>
      <Button label={t('catalog.partner.chooseStore')} onPress={() => router.replace('/')} />
    </Screen>
  );
}

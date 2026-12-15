'use client';

import { PhoneLoginCard } from '@mawi-market/ui';
import { apiUrl, DemoLogin } from './DemoLogin';
import { AccountPanel, usePartnerSession } from './PhoneLogin';
import { TemplateItemsPanel } from './TemplateItemsPanel';

/**
 * Portal do parceiro. Login real por telefone (SPEC-IDN-001) com cadastro e gestão da loja (SPEC-SEL-001).
 * As contas de demonstração continuam disponíveis em desenvolvimento.
 */
export default function PartnerHome() {
  const { status, session } = usePartnerSession();
  if (status === 'loading' || !session) return null;
  if (status === 'signedIn') return <AccountPanel session={session} />;
  return (
    <DemoLogin header={<PhoneLoginCard session={session} apiUrl={apiUrl} />}>
      {({ seller }) => <TemplateItemsPanel key={seller.id} sellerName={seller.name} />}
    </DemoLogin>
  );
}

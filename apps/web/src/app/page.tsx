import Box from '@mui/material/Box';
import Card from '@mui/material/Card';
import CardActionArea from '@mui/material/CardActionArea';
import CardContent from '@mui/material/CardContent';
import Container from '@mui/material/Container';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { colors } from '@mawi-market/tokens';
import { t, type MessageKey } from '@mawi-market/i18n';
import { DeliveryCategories } from './DeliveryCategories';

// Ordem das verticais: ADR-006 (Entrega → Lojas → Desapega).
const verticals: { key: 'delivery' | 'stores' | 'classifieds'; description: MessageKey }[] = [
  { key: 'delivery', description: 'home.delivery' },
  { key: 'stores', description: 'home.stores' },
  { key: 'classifieds', description: 'home.classifieds' },
];

export default function HomePage() {
  return (
    <Container maxWidth="md" sx={{ py: { xs: 3, md: 6 } }}>
      <Typography variant="h3" component="h1" fontWeight={800} color="primary">
        {t('app.name')}
      </Typography>
      <Typography variant="h6" color="text.secondary" sx={{ mb: 3 }}>
        {t('home.headline')}
      </Typography>
      <Stack spacing={2}>
        {verticals.map((v) => (
          <Card key={v.key} variant="outlined">
            <CardActionArea>
              <CardContent sx={{ display: 'flex', gap: 2, alignItems: 'center' }}>
                <Box sx={{ width: 8, alignSelf: 'stretch', borderRadius: 1, bgcolor: colors.vertical[v.key] }} />
                <Box>
                  <Typography variant="h6" fontWeight={700}>
                    {t(`verticals.${v.key}`)}
                  </Typography>
                  <Typography color="text.secondary">{t(v.description)}</Typography>
                  {v.key === 'delivery' && <DeliveryCategories />}
                </Box>
              </CardContent>
            </CardActionArea>
          </Card>
        ))}
      </Stack>
    </Container>
  );
}

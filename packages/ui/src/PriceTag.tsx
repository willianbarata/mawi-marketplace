import Typography, { type TypographyProps } from '@mui/material/Typography';

const brl = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' });

/** Preço em centavos → BRL (docs/50 §3). */
export function PriceTag({ cents, ...props }: { cents: number } & Omit<TypographyProps, 'children'>) {
  return (
    <Typography fontWeight={700} {...props}>
      {brl.format(cents / 100)}
    </Typography>
  );
}

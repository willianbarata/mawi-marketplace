import type { ReactNode } from 'react';
import { Pressable, StyleSheet, Text, TextInput, View, type PressableProps, type TextInputProps } from 'react-native';
import { colors, minTouchTarget, radius, spacing, typography } from '@mawi-market/tokens';

/** Componentes do app com os mesmos tokens da web (CLAUDE.md regra 9). */
export function Screen({ children }: { children: ReactNode }) {
  return <View style={styles.screen}>{children}</View>;
}

export function Title({ children }: { children: ReactNode }) {
  return <Text style={styles.title}>{children}</Text>;
}

export function Body({ children, muted, testID }: { children: ReactNode; muted?: boolean; testID?: string }) {
  return <Text testID={testID} style={[styles.body, muted && styles.muted]}>{children}</Text>;
}

export function Button({
  label,
  variant = 'primary',
  ...props
}: { label: string; variant?: 'primary' | 'outline' } & Omit<PressableProps, 'children'>) {
  const outline = variant === 'outline';
  return (
    <Pressable
      accessibilityRole="button"
      style={({ pressed }) => [
        styles.button,
        outline && styles.buttonOutline,
        pressed && (outline ? styles.pressedOutline : styles.pressed),
      ]}
      {...props}
    >
      <Text style={[styles.buttonText, outline && styles.buttonTextOutline]}>{label}</Text>
    </Pressable>
  );
}

export function Card({ accent, children, testID }: { accent?: string; children: ReactNode; testID?: string }) {
  return (
    <View testID={testID} style={styles.card}>
      {accent ? <View style={[styles.accent, { backgroundColor: accent }]} /> : null}
      <View style={styles.cardBody}>{children}</View>
    </View>
  );
}

const styles = StyleSheet.create({
  screen: { flex: 1, backgroundColor: colors.surface.background, padding: spacing.lg, gap: spacing.md },
  title: { fontSize: typography.size.xxl, fontWeight: typography.weight.bold, color: colors.text.primary },
  body: { fontSize: typography.size.md, color: colors.text.primary },
  muted: { color: colors.text.secondary },
  button: {
    minHeight: minTouchTarget,
    borderRadius: radius.md,
    backgroundColor: colors.brand.main,
    alignItems: 'center',
    justifyContent: 'center',
    paddingHorizontal: spacing.lg,
  },
  pressed: { backgroundColor: colors.brand.dark },
  buttonOutline: { backgroundColor: colors.surface.paper, borderWidth: 1, borderColor: colors.brand.main },
  pressedOutline: { backgroundColor: colors.surface.background },
  buttonText: { color: colors.brand.contrast, fontSize: typography.size.md, fontWeight: typography.weight.semibold },
  buttonTextOutline: { color: colors.brand.main },
  card: {
    flexDirection: 'row',
    backgroundColor: colors.surface.paper,
    borderRadius: radius.lg,
    borderWidth: 1,
    borderColor: colors.surface.border,
    overflow: 'hidden',
  },
  accent: { width: spacing.sm },
  cardBody: { flex: 1, padding: spacing.lg, gap: spacing.xs },
  field: { gap: spacing.xs, flex: 1 },
  label: { fontSize: typography.size.sm, color: colors.text.secondary },
  input: {
    minHeight: minTouchTarget,
    borderWidth: 1,
    borderColor: colors.surface.border,
    borderRadius: radius.md,
    paddingHorizontal: spacing.md,
    backgroundColor: colors.surface.paper,
    fontSize: typography.size.md,
    color: colors.text.primary,
  },
  inputError: { borderColor: colors.danger },
  error: { fontSize: typography.size.xs, color: colors.danger },
  row: {
    minHeight: minTouchTarget,
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    paddingVertical: spacing.md,
    borderBottomWidth: 1,
    borderBottomColor: colors.surface.border,
  },
  rowTrailing: { fontSize: typography.size.md, fontWeight: typography.weight.bold, color: colors.text.primary },
});

export function Field(props: TextInputProps & { label: string; error?: string }) {
  const { label, error, style, ...rest } = props;
  return (
    <View style={styles.field}>
      <Text style={styles.label}>{label}</Text>
      <TextInput accessibilityLabel={label} placeholderTextColor={colors.text.disabled} style={[styles.input, error ? styles.inputError : null, style]} {...rest} />
      {error ? <Text style={styles.error}>{error}</Text> : null}
    </View>
  );
}

export function Row({ title, trailing, onPress }: { title: string; trailing?: string; onPress?: () => void }) {
  return (
    <Pressable accessibilityRole={onPress ? 'button' : undefined} onPress={onPress} style={styles.row}>
      <Text style={styles.body}>{title}</Text>
      {trailing ? <Text style={styles.rowTrailing}>{trailing}</Text> : null}
    </Pressable>
  );
}


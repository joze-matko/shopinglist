import {
  Apple, Baby, Beef, Croissant, CupSoda, Dog, Gift, HeartPulse, Home, Milk, Package, PartyPopper, Pill,
  ShoppingBasket, ShoppingCart, Snowflake, SprayCan, Store, Tag, Utensils, Wheat, type LucideProps,
} from 'lucide-react'

/** Explicit icon map keeps the bundle small (no dynamic import of the whole icon set). */
const ICONS = {
  apple: Apple, baby: Baby, beef: Beef, croissant: Croissant, 'cup-soda': CupSoda, dog: Dog, gift: Gift,
  'heart-pulse': HeartPulse, home: Home, milk: Milk, package: Package, 'party-popper': PartyPopper, pill: Pill,
  'shopping-basket': ShoppingBasket, 'shopping-cart': ShoppingCart, snowflake: Snowflake, 'spray-can': SprayCan,
  store: Store, tag: Tag, utensils: Utensils, wheat: Wheat,
} as const

export function AppIcon({ name, ...props }: { name: string } & LucideProps) {
  const Icon = ICONS[name as keyof typeof ICONS] ?? Tag
  return <Icon {...props} />
}

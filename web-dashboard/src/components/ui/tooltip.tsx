import * as React from 'react';
import * as TooltipPrimitive from '@radix-ui/react-tooltip';
import { cn } from '@/lib/utils';

/* Ported from Inbex frontend/src/components/ui/tooltip.tsx: closed on touch screens,
   opens on keyboard focus only, 140 ms lift-in. */
export const TooltipProvider = TooltipPrimitive.Provider;

const noHoverQuery = '(hover: none)';
const subscribeNoHover = (onChange: () => void) => {
  if (typeof window === 'undefined' || !window.matchMedia) return () => undefined;
  const mq = window.matchMedia(noHoverQuery);
  mq.addEventListener?.('change', onChange);
  return () => mq.removeEventListener?.('change', onChange);
};
const readNoHover = () => typeof window !== 'undefined' && !!window.matchMedia?.(noHoverQuery).matches;

export function Tooltip(props: React.ComponentPropsWithoutRef<typeof TooltipPrimitive.Root>) {
  const noHover = React.useSyncExternalStore(subscribeNoHover, readNoHover, () => false);
  return <TooltipPrimitive.Root {...props} {...(noHover ? { open: false } : {})} />;
}

export const TooltipTrigger = React.forwardRef<
  React.ElementRef<typeof TooltipPrimitive.Trigger>,
  React.ComponentPropsWithoutRef<typeof TooltipPrimitive.Trigger>
>(({ onFocus, ...props }, ref) => (
  <TooltipPrimitive.Trigger
    ref={ref}
    onFocus={(e) => {
      onFocus?.(e);
      // `:focus-visible` is supported by every browser this dashboard targets.
      if (!e.currentTarget.matches(':focus-visible')) e.preventDefault();
    }}
    {...props}
  />
));
TooltipTrigger.displayName = TooltipPrimitive.Trigger.displayName;

export const TooltipContent = React.forwardRef<
  React.ElementRef<typeof TooltipPrimitive.Content>,
  React.ComponentPropsWithoutRef<typeof TooltipPrimitive.Content>
>(({ className, sideOffset = 6, ...props }, ref) => (
  <TooltipPrimitive.Portal>
    <TooltipPrimitive.Content
      ref={ref}
      sideOffset={sideOffset}
      className={cn(
        'z-[200] overflow-hidden rounded-lg bg-foreground px-2.5 py-1.5 text-[11px] font-semibold text-background shadow-elevated animate-lift-in',
        className
      )}
      {...props}
    />
  </TooltipPrimitive.Portal>
));
TooltipContent.displayName = TooltipPrimitive.Content.displayName;

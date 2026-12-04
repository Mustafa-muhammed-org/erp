import React, { createContext, useContext, useState, useRef, useEffect, useMemo } from 'react';
import { cn } from '@/lib/utils';
import { ChevronDown, Check } from '@/components/shared/icons';

interface SelectContextType {
  value: string;
  onValueChange?: (val: string) => void;
  isOpen: boolean;
  setIsOpen: React.Dispatch<React.SetStateAction<boolean>>;
  registerItem: (val: string, label: React.ReactNode) => void;
  selectedLabel: React.ReactNode;
  disabled?: boolean;
}

const SelectContext = createContext<SelectContextType | null>(null);

const UUID_LIKE_REGEX = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

function collectSelectLabels(
  nodes: React.ReactNode,
  map: Record<string, React.ReactNode> = {}
): Record<string, React.ReactNode> {
  React.Children.forEach(nodes, (child) => {
    if (!React.isValidElement(child)) return;
    const props = child.props as { value?: unknown; children?: React.ReactNode };
    if (typeof props.value === 'string' && props.children !== undefined && props.children !== null) {
      map[props.value] = props.children;
    }
    if (props.children !== undefined && props.children !== null) {
      collectSelectLabels(props.children, map);
    }
  });
  return map;
}

export interface SelectProps {
  value?: string;
  defaultValue?: string;
  onValueChange?: (value: string) => void;
  disabled?: boolean;
  children: React.ReactNode;
}

export function Select({ value: controlledValue, defaultValue = '', onValueChange, disabled = false, children }: SelectProps) {
  const [internalValue, setInternalValue] = useState<string>(defaultValue);
  const [isOpen, setIsOpen] = useState<boolean>(false);
  const [itemsMap, setItemsMap] = useState<Record<string, React.ReactNode>>({});
  const selectRef = useRef<HTMLDivElement>(null);

  const staticLabels = useMemo(() => collectSelectLabels(children), [children]);

  const value = controlledValue !== undefined ? controlledValue : internalValue;

  const handleValueChange = (val: string) => {
    if (controlledValue === undefined) {
      setInternalValue(val);
    }
    onValueChange?.(val);
    setIsOpen(false);
  };

  const registerItem = (val: string, label: React.ReactNode) => {
    setItemsMap(prev => {
      if (prev[val] === label) return prev;
      return { ...prev, [val]: label };
    });
  };

  useEffect(() => {
    const handleClickOutside = (e: MouseEvent) => {
      if (selectRef.current && !selectRef.current.contains(e.target as Node)) {
        setIsOpen(false);
      }
    };
    if (isOpen) {
      document.addEventListener('mousedown', handleClickOutside);
    }
    return () => {
      document.removeEventListener('mousedown', handleClickOutside);
    };
  }, [isOpen]);

  const resolvedLabel = staticLabels[value] ?? itemsMap[value] ?? null;

  return (
    <SelectContext.Provider
      value={{
        value,
        onValueChange: handleValueChange,
        isOpen,
        setIsOpen,
        registerItem,
        selectedLabel: resolvedLabel,
        disabled
      }}
    >
      <div ref={selectRef} className="relative w-full">
        {children}
      </div>
    </SelectContext.Provider>
  );
}

export interface SelectTriggerProps extends React.ButtonHTMLAttributes<HTMLButtonElement> {
  children?: React.ReactNode;
  className?: string;
}

export function SelectTrigger({ children, className = '', id, ...props }: SelectTriggerProps) {
  const ctx = useContext(SelectContext);
  if (!ctx) throw new Error('SelectTrigger must be used within Select');

  return (
    <button
      id={id}
      type="button"
      role="combobox"
      aria-expanded={ctx.isOpen}
      disabled={ctx.disabled || props.disabled}
      onClick={() => {
        if (!ctx.disabled && !props.disabled) {
          ctx.setIsOpen(prev => !prev);
        }
      }}
      className={cn('flex h-10 w-full items-center justify-between rounded-xl border border-input bg-card px-3 py-2 text-[13px] text-foreground shadow-2xs placeholder:text-muted-foreground focus:outline-none focus:border-primary focus:ring-2 focus:ring-ring disabled:cursor-not-allowed disabled:opacity-50 transition-[border-color,box-shadow] duration-150', className)}
      {...props}
    >
      <span className="truncate text-start flex-1">{children}</span>
      <ChevronDown className={`h-4 w-4 shrink-0 text-muted-foreground transition-transform duration-200 ms-2 ${ctx.isOpen ? 'rotate-180' : ''}`} />
    </button>
  );
}

export interface SelectValueProps {
  placeholder?: string;
  className?: string;
}

export function SelectValue({ placeholder = 'Select...', className = '' }: SelectValueProps) {
  const ctx = useContext(SelectContext);
  if (!ctx) throw new Error('SelectValue must be used within Select');

  const safeFallback = ctx.value && !UUID_LIKE_REGEX.test(ctx.value) ? ctx.value : '';
  const content = ctx.selectedLabel || safeFallback;

  return (
    <span className={`block truncate ${!content ? 'text-muted-foreground' : 'text-foreground font-medium'} ${className}`}>
      {content || placeholder}
    </span>
  );
}

export function SelectGroup({ children, className = '' }: { children: React.ReactNode; className?: string }) {
  return (
    <div role="group" className={`py-0.5 ${className}`}>
      {children}
    </div>
  );
}

export function SelectLabel({ children, className = '' }: { children: React.ReactNode; className?: string }) {
  return (
    <div className={`px-2.5 py-1 text-[11px] font-bold text-muted-foreground/80 tracking-wide select-none ${className}`}>
      {children}
    </div>
  );
}

export interface SelectContentProps extends React.HTMLAttributes<HTMLDivElement> {
  className?: string;
  children: React.ReactNode;
}

export function SelectContent({ className = '', children, ...props }: SelectContentProps) {
  const ctx = useContext(SelectContext);
  if (!ctx) throw new Error('SelectContent must be used within Select');

  if (!ctx.isOpen) return null;

  return (
    <div
      className={`absolute top-full z-50 mt-1.5 max-h-60 min-w-[8rem] w-full overflow-y-auto rounded-xl border border-border bg-popover text-popover-foreground p-1 shadow-elevated animate-lift-in ${className}`}
      style={{
        backgroundColor: 'var(--popover, var(--card))',
        color: 'var(--popover-foreground, var(--foreground))',
        borderColor: 'var(--border)'
      }}
      {...props}
    >
      {children}
    </div>
  );
}

export interface SelectItemProps extends React.HTMLAttributes<HTMLDivElement> {
  value: string;
  disabled?: boolean;
  className?: string;
  children: React.ReactNode;
}

export function SelectItem({ value, disabled = false, className = '', children, ...props }: SelectItemProps) {
  const ctx = useContext(SelectContext);
  if (!ctx) throw new Error('SelectItem must be used within Select');

  useEffect(() => {
    ctx.registerItem(value, children);
  }, [value, children]);

  const isSelected = ctx.value === value;

  return (
    <div
      role="option"
      aria-selected={isSelected}
      onClick={() => {
        if (!disabled) {
          ctx.onValueChange?.(value);
        }
      }}
      className={`relative flex w-full cursor-pointer select-none items-center justify-between rounded-lg py-2 px-3 text-[13px] outline-none transition-colors hover:bg-muted hover:text-foreground ${isSelected ? 'bg-primary/10 text-primary font-semibold' : 'text-foreground/90'} ${disabled ? 'pointer-events-none opacity-50' : ''} ${className}`}
      {...props}
    >
      <span className="truncate">{children}</span>
      {isSelected && <Check className="h-4 w-4 text-primary shrink-0 ms-2" />}
    </div>
  );
}

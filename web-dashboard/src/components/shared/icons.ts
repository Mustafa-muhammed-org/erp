/**
 * Hugeicons behind lucide-style names (Firmont design system, same approach as Inbex
 * frontend/src/components/shared/HugeiconsAdapter.tsx). Screens import icons from here
 * instead of lucide-react, so the whole dashboard uses one icon family.
 * Defaults: size 16, stroke width 1.8.
 */
import { createElement, type FC, type SVGProps } from 'react';
import { HugeiconsIcon, type IconSvgElement } from '@hugeicons/react';
import {
  Activity01Icon,
  Add01Icon,
  AddCircleIcon,
  AiBrain01Icon,
  Alert02Icon,
  AlertCircleIcon,
  AnalyticsDownIcon,
  AnalyticsUpIcon,
  ArrowDown01Icon,
  ArrowDownLeft01Icon,
  ArrowDownRight01Icon,
  ArrowLeft01Icon,
  ArrowLeftRightIcon,
  ArrowRight01Icon,
  ArrowShrink02Icon,
  ArrowTurnBackwardIcon,
  ArrowUp01Icon,
  ArrowUpDownIcon,
  ArrowUpRight01Icon,
  Award01Icon,
  BalanceScaleIcon,
  BankIcon,
  BarChartIcon,
  BarCode01Icon,
  BotIcon,
  BubbleChatIcon,
  Building04Icon,
  BulbIcon,
  Calculator01Icon,
  Calendar01Icon,
  Calendar02Icon,
  Calendar03Icon,
  Camera01Icon,
  Cancel01Icon,
  CancelCircleIcon,
  CenterFocusIcon,
  ChartLineData01Icon,
  CheckmarkCircle01Icon,
  ChevronDownIcon,
  ChevronLeftIcon,
  ChevronRightIcon,
  ChevronUpIcon,
  CloudUploadIcon,
  Coins01Icon,
  CommandIcon,
  Compass01Icon,
  ComputerIcon,
  Copy01Icon,
  CpuIcon,
  CrownIcon,
  Database01Icon,
  DatabaseRestoreIcon,
  Delete02Icon,
  DeliveryTruck01Icon,
  DeviceAccessIcon,
  DollarCircleIcon,
  DollarSquareIcon,
  Door01Icon,
  Download01Icon,
  Download04Icon,
  Edit02Icon,
  Exchange01Icon,
  ExternalLinkIcon,
  File02Icon,
  FileSpreadsheetIcon,
  FilterIcon,
  FlashIcon,
  FloppyDiskIcon,
  FolderTreeIcon,
  GiftIcon,
  Globe02Icon,
  GridIcon,
  HardDriveIcon,
  HashtagIcon,
  HelpCircleIcon,
  Hold01Icon,
  HourglassIcon,
  ImageAdd01Icon,
  InboxIcon,
  InformationCircleIcon,
  Invoice01Icon,
  Key01Icon,
  LanguageSkillIcon,
  Layers01Icon,
  LayoutTable01Icon,
  LayoutThreeColumnIcon,
  Loading03Icon,
  Location01Icon,
  LockIcon,
  Login01Icon,
  Logout01Icon,
  Mail01Icon,
  MailValidation01Icon,
  Menu01Icon,
  Maximize01Icon,
  MenuSquareIcon,
  MinusSignCircleIcon,
  MinusSignIcon,
  Money01Icon,
  Moon01Icon,
  MoreVerticalIcon,
  Notification01Icon,
  Notification02Icon,
  OctagonAlertIcon,
  PackageAddIcon,
  PackageDeliveredIcon,
  PackageIcon,
  PackageMovingIcon,
  PackageOpenIcon,
  PackageRemoveIcon,
  PaletteIcon,
  PauseIcon,
  Payment02Icon,
  PencilEdit02Icon,
  PercentCircleIcon,
  PieChartIcon,
  PlayCircleIcon,
  PowerServiceIcon,
  PrinterIcon,
  PuzzleIcon,
  QrCode01Icon,
  QrCodeScanIcon,
  Refresh01Icon,
  RulerIcon,
  SafeIcon,
  Search01Icon,
  SecurityBlockIcon,
  SentIcon,
  ServerIcon,
  Settings01Icon,
  Share08Icon,
  Shield01Icon,
  ShieldAlertIcon,
  ShieldCheckIcon,
  ShoppingBag01Icon,
  ShoppingCart01Icon,
  SidebarLeft01Icon,
  SidebarLeftIcon,
  SidebarRight01Icon,
  SidebarRightIcon,
  SlidersHorizontalIcon,
  SmartPhone01Icon,
  SmileIcon,
  SnowIcon,
  Sorting05Icon,
  SparklesIcon,
  SquareUnlock02Icon,
  StarIcon,
  Store01Icon,
  Sun01Icon,
  Tag01Icon,
  TelephoneIcon,
  Tick02Icon,
  TickDouble01Icon,
  Ticket01Icon,
  Time01Icon,
  Time02Icon,
  Timer01Icon,
  UnavailableIcon,
  UndoIcon,
  Unlink01Icon,
  Upload01Icon,
  Upload04Icon,
  User02Icon,
  UserAdd01Icon,
  UserCheck01Icon,
  UserGroupIcon,
  UserRemove01Icon,
  UserSettings01Icon,
  ViewIcon,
  ViewOffIcon,
  Wallet01Icon,
  WarehouseIcon,
  Wrench01Icon,
  ZoomInAreaIcon,
  ZoomOutAreaIcon,
} from '@hugeicons/core-free-icons';

export interface IconProps extends Omit<SVGProps<SVGSVGElement>, 'ref' | 'color'> {
  size?: number | string;
  strokeWidth?: number | string;
  className?: string;
  color?: string;
}

export type IconComponent = FC<IconProps>;

function toNumber(value: number | string | undefined, fallback: number): number {
  if (typeof value === 'number') return value;
  if (typeof value === 'string') {
    const parsed = parseFloat(value);
    return Number.isFinite(parsed) ? parsed : fallback;
  }
  return fallback;
}

function createIcon(icon: IconSvgElement, displayName: string): IconComponent {
  const Component: IconComponent = ({ size, strokeWidth, className, color, ...props }) =>
    createElement(HugeiconsIcon, {
      icon,
      size: toNumber(size, 16),
      strokeWidth: toNumber(strokeWidth, 1.8),
      color: color ?? 'currentColor',
      className,
      ...props,
    });
  Component.displayName = displayName;
  return Component;
}

export const Activity = createIcon(Activity01Icon, 'Activity');
export const AlertCircle = createIcon(AlertCircleIcon, 'AlertCircle');
export const AlertOctagon = createIcon(OctagonAlertIcon, 'AlertOctagon');
export const AlertTriangle = createIcon(Alert02Icon, 'AlertTriangle');
export const ArrowDown = createIcon(ArrowDown01Icon, 'ArrowDown');
export const ArrowDownLeft = createIcon(ArrowDownLeft01Icon, 'ArrowDownLeft');
export const ArrowDownRight = createIcon(ArrowDownRight01Icon, 'ArrowDownRight');
export const ArrowDownToLine = createIcon(Download04Icon, 'ArrowDownToLine');
export const ArrowDownUp = createIcon(ArrowUpDownIcon, 'ArrowDownUp');
export const ArrowLeft = createIcon(ArrowLeft01Icon, 'ArrowLeft');
export const ArrowLeftRight = createIcon(ArrowLeftRightIcon, 'ArrowLeftRight');
export const ArrowRight = createIcon(ArrowRight01Icon, 'ArrowRight');
export const ArrowRightLeft = createIcon(Exchange01Icon, 'ArrowRightLeft');
export const ArrowUp = createIcon(ArrowUp01Icon, 'ArrowUp');
export const ArrowUpDown = createIcon(Sorting05Icon, 'ArrowUpDown');
export const ArrowUpFromLine = createIcon(Upload04Icon, 'ArrowUpFromLine');
export const ArrowUpRight = createIcon(ArrowUpRight01Icon, 'ArrowUpRight');
export const Award = createIcon(Award01Icon, 'Award');
export const Ban = createIcon(UnavailableIcon, 'Ban');
export const Banknote = createIcon(Money01Icon, 'Banknote');
export const BarChart3 = createIcon(BarChartIcon, 'BarChart3');
export const Barcode = createIcon(BarCode01Icon, 'Barcode');
export const Bell = createIcon(Notification01Icon, 'Bell');
export const BellRing = createIcon(Notification02Icon, 'BellRing');
export const Bot = createIcon(BotIcon, 'Bot');
export const Box = createIcon(PackageIcon, 'Box');
export const Boxes = createIcon(PackageMovingIcon, 'Boxes');
export const BrainCircuit = createIcon(AiBrain01Icon, 'BrainCircuit');
export const Building2 = createIcon(Building04Icon, 'Building2');
export const Calculator = createIcon(Calculator01Icon, 'Calculator');
export const Calendar = createIcon(Calendar01Icon, 'Calendar');
export const CalendarClock = createIcon(Calendar02Icon, 'CalendarClock');
export const CalendarDays = createIcon(Calendar03Icon, 'CalendarDays');
export const Camera = createIcon(Camera01Icon, 'Camera');
export const Check = createIcon(Tick02Icon, 'Check');
export const CheckCheck = createIcon(TickDouble01Icon, 'CheckCheck');
export const CheckCircle = createIcon(CheckmarkCircle01Icon, 'CheckCircle');
export const CheckCircle2 = createIcon(CheckmarkCircle01Icon, 'CheckCircle2');
export const ChevronDown = createIcon(ChevronDownIcon, 'ChevronDown');
export const ChevronLeft = createIcon(ChevronLeftIcon, 'ChevronLeft');
export const ChevronRight = createIcon(ChevronRightIcon, 'ChevronRight');
export const ChevronUp = createIcon(ChevronUpIcon, 'ChevronUp');
export const CircleDollarSign = createIcon(DollarCircleIcon, 'CircleDollarSign');
export const Clock = createIcon(Time01Icon, 'Clock');
export const CloudUpload = createIcon(CloudUploadIcon, 'CloudUpload');
export const Coins = createIcon(Coins01Icon, 'Coins');
export const Columns3 = createIcon(LayoutThreeColumnIcon, 'Columns3');
export const Command = createIcon(CommandIcon, 'Command');
export const Compass = createIcon(Compass01Icon, 'Compass');
export const Copy = createIcon(Copy01Icon, 'Copy');
export const CornerDownLeft = createIcon(ArrowTurnBackwardIcon, 'CornerDownLeft');
export const Cpu = createIcon(CpuIcon, 'Cpu');
export const CreditCard = createIcon(Payment02Icon, 'CreditCard');
export const Crown = createIcon(CrownIcon, 'Crown');
export const Database = createIcon(Database01Icon, 'Database');
export const DatabaseBackup = createIcon(DatabaseRestoreIcon, 'DatabaseBackup');
export const DollarSign = createIcon(DollarSquareIcon, 'DollarSign');
export const DoorOpen = createIcon(Door01Icon, 'DoorOpen');
export const Download = createIcon(Download01Icon, 'Download');
export const Edit = createIcon(Edit02Icon, 'Edit');
export const Edit2 = createIcon(Edit02Icon, 'Edit2');
export const Edit3 = createIcon(Edit02Icon, 'Edit3');
export const ExternalLink = createIcon(ExternalLinkIcon, 'ExternalLink');
export const Eye = createIcon(ViewIcon, 'Eye');
export const EyeOff = createIcon(ViewOffIcon, 'EyeOff');
export const FileSpreadsheet = createIcon(FileSpreadsheetIcon, 'FileSpreadsheet');
export const FileText = createIcon(File02Icon, 'FileText');
export const Filter = createIcon(FilterIcon, 'Filter');
export const FolderTree = createIcon(FolderTreeIcon, 'FolderTree');
export const Gift = createIcon(GiftIcon, 'Gift');
export const Globe = createIcon(Globe02Icon, 'Globe');
export const Globe2 = createIcon(Globe02Icon, 'Globe2');
export const Hand = createIcon(Hold01Icon, 'Hand');
export const HardDrive = createIcon(HardDriveIcon, 'HardDrive');
export const Hash = createIcon(HashtagIcon, 'Hash');
export const HelpCircle = createIcon(HelpCircleIcon, 'HelpCircle');
export const History = createIcon(Time02Icon, 'History');
export const Hourglass = createIcon(HourglassIcon, 'Hourglass');
export const ImagePlus = createIcon(ImageAdd01Icon, 'ImagePlus');
export const Inbox = createIcon(InboxIcon, 'Inbox');
export const Info = createIcon(InformationCircleIcon, 'Info');
export const KeyRound = createIcon(Key01Icon, 'KeyRound');
export const Landmark = createIcon(BankIcon, 'Landmark');
export const Languages = createIcon(LanguageSkillIcon, 'Languages');
export const Layers = createIcon(Layers01Icon, 'Layers');
export const LayoutGrid = createIcon(GridIcon, 'LayoutGrid');
export const LayoutTemplate = createIcon(LayoutTable01Icon, 'LayoutTemplate');
export const Lightbulb = createIcon(BulbIcon, 'Lightbulb');
export const LineChart = createIcon(ChartLineData01Icon, 'LineChart');
export const List = createIcon(MenuSquareIcon, 'List');
export const Loader2 = createIcon(Loading03Icon, 'Loader2');
export const Lock = createIcon(LockIcon, 'Lock');
export const LogIn = createIcon(Login01Icon, 'LogIn');
export const LogOut = createIcon(Logout01Icon, 'LogOut');
export const Mail = createIcon(Mail01Icon, 'Mail');
export const MailCheck = createIcon(MailValidation01Icon, 'MailCheck');
export const MapPin = createIcon(Location01Icon, 'MapPin');
export const Maximize = createIcon(Maximize01Icon, 'Maximize');
export const Maximize2 = createIcon(Maximize01Icon, 'Maximize2');
export const MessageCircle = createIcon(BubbleChatIcon, 'MessageCircle');
export const Menu = createIcon(Menu01Icon, 'Menu');
export const Minimize = createIcon(ArrowShrink02Icon, 'Minimize');
export const Minus = createIcon(MinusSignIcon, 'Minus');
export const MinusCircle = createIcon(MinusSignCircleIcon, 'MinusCircle');
export const Monitor = createIcon(ComputerIcon, 'Monitor');
export const MonitorSmartphone = createIcon(DeviceAccessIcon, 'MonitorSmartphone');
export const Moon = createIcon(Moon01Icon, 'Moon');
export const MoreHorizontal = createIcon(MoreVerticalIcon, 'MoreHorizontal');
export const MoreVertical = createIcon(MoreVerticalIcon, 'MoreVertical');
export const Package = createIcon(PackageIcon, 'Package');
export const PackageCheck = createIcon(PackageDeliveredIcon, 'PackageCheck');
export const PackageOpen = createIcon(PackageOpenIcon, 'PackageOpen');
export const PackagePlus = createIcon(PackageAddIcon, 'PackagePlus');
export const PackageX = createIcon(PackageRemoveIcon, 'PackageX');
export const Palette = createIcon(PaletteIcon, 'Palette');
export const PanelLeftClose = createIcon(SidebarLeft01Icon, 'PanelLeftClose');
export const PanelLeftOpen = createIcon(SidebarLeftIcon, 'PanelLeftOpen');
export const PanelRightClose = createIcon(SidebarRight01Icon, 'PanelRightClose');
export const PanelRightOpen = createIcon(SidebarRightIcon, 'PanelRightOpen');
export const PauseCircle = createIcon(PauseIcon, 'PauseCircle');
export const Pencil = createIcon(PencilEdit02Icon, 'Pencil');
export const PencilRuler = createIcon(PencilEdit02Icon, 'PencilRuler');
export const Percent = createIcon(PercentCircleIcon, 'Percent');
export const Phone = createIcon(TelephoneIcon, 'Phone');
export const PieChart = createIcon(PieChartIcon, 'PieChart');
export const PlayCircle = createIcon(PlayCircleIcon, 'PlayCircle');
export const Plus = createIcon(Add01Icon, 'Plus');
export const PlusCircle = createIcon(AddCircleIcon, 'PlusCircle');
export const Power = createIcon(PowerServiceIcon, 'Power');
export const Printer = createIcon(PrinterIcon, 'Printer');
export const Puzzle = createIcon(PuzzleIcon, 'Puzzle');
export const QrCode = createIcon(QrCode01Icon, 'QrCode');
export const Receipt = createIcon(Invoice01Icon, 'Receipt');
export const ReceiptText = createIcon(Invoice01Icon, 'ReceiptText');
export const RefreshCw = createIcon(Refresh01Icon, 'RefreshCw');
export const RotateCcw = createIcon(Refresh01Icon, 'RotateCcw');
export const RotateCw = createIcon(Refresh01Icon, 'RotateCw');
export const Ruler = createIcon(RulerIcon, 'Ruler');
export const Save = createIcon(FloppyDiskIcon, 'Save');
export const Scale = createIcon(BalanceScaleIcon, 'Scale');
export const Scan = createIcon(CenterFocusIcon, 'Scan');
export const ScanLine = createIcon(QrCodeScanIcon, 'ScanLine');
export const Search = createIcon(Search01Icon, 'Search');
export const Send = createIcon(SentIcon, 'Send');
export const Server = createIcon(ServerIcon, 'Server');
export const Settings = createIcon(Settings01Icon, 'Settings');
export const Settings2 = createIcon(SlidersHorizontalIcon, 'Settings2');
export const Share = createIcon(Share08Icon, 'Share');
export const Shield = createIcon(Shield01Icon, 'Shield');
export const ShieldAlert = createIcon(ShieldAlertIcon, 'ShieldAlert');
export const ShieldCheck = createIcon(ShieldCheckIcon, 'ShieldCheck');
export const ShieldOff = createIcon(SecurityBlockIcon, 'ShieldOff');
export const ShoppingBag = createIcon(ShoppingBag01Icon, 'ShoppingBag');
export const ShoppingCart = createIcon(ShoppingCart01Icon, 'ShoppingCart');
export const Sliders = createIcon(SlidersHorizontalIcon, 'Sliders');
export const SlidersHorizontal = createIcon(SlidersHorizontalIcon, 'SlidersHorizontal');
export const Smartphone = createIcon(SmartPhone01Icon, 'Smartphone');
export const Smile = createIcon(SmileIcon, 'Smile');
export const Snowflake = createIcon(SnowIcon, 'Snowflake');
export const Sparkles = createIcon(SparklesIcon, 'Sparkles');
export const Star = createIcon(StarIcon, 'Star');
export const Store = createIcon(Store01Icon, 'Store');
export const Sun = createIcon(Sun01Icon, 'Sun');
export const Tag = createIcon(Tag01Icon, 'Tag');
export const Ticket = createIcon(Ticket01Icon, 'Ticket');
export const Timer = createIcon(Timer01Icon, 'Timer');
export const Trash2 = createIcon(Delete02Icon, 'Trash2');
export const TrendingDown = createIcon(AnalyticsDownIcon, 'TrendingDown');
export const TrendingUp = createIcon(AnalyticsUpIcon, 'TrendingUp');
export const Truck = createIcon(DeliveryTruck01Icon, 'Truck');
export const Undo2 = createIcon(UndoIcon, 'Undo2');
export const Unlink = createIcon(Unlink01Icon, 'Unlink');
export const Unlock = createIcon(SquareUnlock02Icon, 'Unlock');
export const Upload = createIcon(Upload01Icon, 'Upload');
export const User = createIcon(User02Icon, 'User');
export const UserCheck = createIcon(UserCheck01Icon, 'UserCheck');
export const UserCog = createIcon(UserSettings01Icon, 'UserCog');
export const UserPlus = createIcon(UserAdd01Icon, 'UserPlus');
export const UserX = createIcon(UserRemove01Icon, 'UserX');
export const Users = createIcon(UserGroupIcon, 'Users');
export const Vault = createIcon(SafeIcon, 'Vault');
export const Wallet = createIcon(Wallet01Icon, 'Wallet');
export const Warehouse = createIcon(WarehouseIcon, 'Warehouse');
export const Wrench = createIcon(Wrench01Icon, 'Wrench');
export const X = createIcon(Cancel01Icon, 'X');
export const XCircle = createIcon(CancelCircleIcon, 'XCircle');
export const Zap = createIcon(FlashIcon, 'Zap');
export const ZoomIn = createIcon(ZoomInAreaIcon, 'ZoomIn');
export const ZoomOut = createIcon(ZoomOutAreaIcon, 'ZoomOut');

export type RepairTicketStatus =
  | 'Received'
  | 'InProgress'
  | 'AwaitingApproval'
  | 'ReadyForPickup'
  | 'Delivered'
  | 'Cancelled';

export type RepairPartStatus = 'POSTED' | 'REVERSED' | 'REVERSAL';
export type RepairPaymentStatus = 'UNPAID' | 'PAID' | 'VOID';

export interface RepairTicketPart {
  id: string;
  ticketId: string;
  warehouseId: string;
  warehouseName: string;
  productId: string;
  productName: string;
  productSku: string;
  quantity: number;
  unitCost: number;
  unitPrice: number;
  lineCostTotal: number;
  linePriceTotal: number;
  stockMovementId?: string | null;
  status: RepairPartStatus;
  reversalOfPartId?: string | null;
  reversedBy?: string | null;
  reversedAtUtc?: string | null;
  reversalReason?: string | null;
  notes?: string | null;
  createdBy: string;
  createdAtUtc: string;
}

export interface RepairTicket {
  id: string;
  branchId: string;
  branchName: string;
  ticketNumber: string;
  customerId?: string | null;
  customerName: string;
  customerPhone?: string | null;
  deviceName: string;
  deviceModel?: string | null;
  serialNumber?: string | null;
  issueDescription: string;
  diagnosisNotes?: string | null;
  technicianName?: string | null;
  status: RepairTicketStatus;
  currency: string;
  estimatedCost: number;
  laborFee: number;
  partsTotalCharge: number;
  partsTotalCost: number;
  discountAmount: number;
  totalAmount: number;
  paymentStatus: RepairPaymentStatus;
  paymentMethod?: string | null;
  cashBoxId?: string | null;
  cashBoxName?: string | null;
  shiftId?: string | null;
  treasuryTransactionId?: string | null;
  receivedAtUtc: string;
  readyAtUtc?: string | null;
  deliveredAtUtc?: string | null;
  cancelledAtUtc?: string | null;
  cancelReason?: string | null;
  notes?: string | null;
  createdBy: string;
  createdAtUtc: string;
  updatedAtUtc: string;
  parts: RepairTicketPart[];
}

export interface RepairTicketListResponse {
  items: RepairTicket[];
  totalCount: number;
  page: number;
  pageSize: number;
}

export interface RepairWorkshopSummary {
  openCount: number;
  receivedCount: number;
  inProgressCount: number;
  awaitingApprovalCount: number;
  readyForPickupCount: number;
  deliveredCount: number;
  cancelledCount: number;
  totalRevenue: number;
  totalPartsCost: number;
  totalLaborRevenue: number;
  netWorkshopMargin: number;
}

export interface CreateRepairTicketPayload {
  branchId?: string | null;
  customerId?: string | null;
  customerName: string;
  customerPhone?: string | null;
  deviceName: string;
  deviceModel?: string | null;
  serialNumber?: string | null;
  issueDescription: string;
  diagnosisNotes?: string | null;
  technicianName?: string | null;
  estimatedCost?: number;
  laborFee?: number;
  notes?: string | null;
}

export interface UpdateRepairTicketPayload {
  diagnosisNotes?: string | null;
  technicianName?: string | null;
  estimatedCost?: number | null;
  laborFee?: number | null;
  discountAmount?: number | null;
  notes?: string | null;
}

export interface AddRepairPartPayload {
  warehouseId: string;
  productId: string;
  quantity: number;
  notes?: string | null;
}

export interface DeliverRepairTicketPayload {
  paymentMethod: string;
  cashBoxId?: string | null;
  shiftId?: string | null;
  laborFee?: number | null;
  discountAmount?: number | null;
  notes?: string | null;
}

export interface RepairWarehouseOption {
  id: string;
  name: string;
  branchId?: string | null;
  isActive?: boolean;
}

export interface RepairProductOption {
  id: string;
  name: string;
  sku: string;
  sellingPrice: number;
  costPrice?: number;
  totalStock?: number;
}

export interface RepairCustomerOption {
  id: string;
  name: string;
  phone?: string | null;
}

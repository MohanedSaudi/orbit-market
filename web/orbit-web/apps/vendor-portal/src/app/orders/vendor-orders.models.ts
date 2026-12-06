export interface VendorPickListLine {
  readonly subOrderId: string;
  readonly orderGroupId: string;
  readonly orderLineId: string;
  readonly skuId: string;
  readonly skuCode: string;
  readonly quantity: number;
  readonly placedAt: string;
  readonly confirmedAt: string;
}

export interface ListVendorPickListResponse {
  readonly storeId: string;
  readonly lines: readonly VendorPickListLine[];
}

export interface VendorPickOrderGroup {
  readonly subOrderId: string;
  readonly orderGroupId: string;
  readonly placedAt: string;
  readonly confirmedAt: string;
  readonly lines: readonly VendorPickListLine[];
}

export interface SubOrderTransitionResponse {
  readonly subOrderId: string;
  readonly orderGroupId: string;
  readonly storeId: string;
  readonly status: string;
  readonly occurredAt: string;
}

export interface CreateShipmentRequest {
  readonly subOrderId: string;
  readonly carrierCode: string | null;
  readonly manualTrackingNumber: string | null;
}

export interface CreateShipmentResponse {
  readonly shipmentId: string;
  readonly subOrderId: string;
  readonly storeId: string;
  readonly status: string;
  readonly carrierCode: string;
  readonly trackingNumber: string;
  readonly labelUrl: string;
  readonly isManualFallback: boolean;
  readonly createdAt: string;
}

export interface VendorShipmentItem {
  readonly shipmentId: string;
  readonly subOrderId: string;
  readonly storeId: string;
  readonly direction: string;
  readonly status: string;
  readonly carrierCode: string;
  readonly trackingNumber: string;
  readonly createdAt: string;
  readonly updatedAt: string;
  readonly deliveredAt: string | null;
  readonly failedAt: string | null;
}

export interface ListVendorShipmentsResponse {
  readonly storeId: string;
  readonly shipments: readonly VendorShipmentItem[];
}

export const UUID_PATTERN =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export function groupPickListBySubOrder(
  lines: readonly VendorPickListLine[],
): readonly VendorPickOrderGroup[] {
  const groups = new Map<string, VendorPickListLine[]>();
  const orderedIds: string[] = [];

  for (const line of lines) {
    const existing = groups.get(line.subOrderId);
    if (existing) {
      existing.push(line);
    } else {
      orderedIds.push(line.subOrderId);
      groups.set(line.subOrderId, [line]);
    }
  }

  return orderedIds.map((subOrderId) => {
    const groupLines = groups.get(subOrderId) ?? [];
    const first = groupLines[0];
    return {
      subOrderId,
      orderGroupId: first.orderGroupId,
      placedAt: first.placedAt,
      confirmedAt: first.confirmedAt,
      lines: groupLines,
    };
  });
}

export function isSafeLabelUrl(raw: string | null | undefined): boolean {
  if (!raw) {
    return false;
  }
  const trimmed = raw.trim();
  return (
    trimmed.startsWith('https://') ||
    trimmed.startsWith('http://') ||
    (trimmed.startsWith('/') && !trimmed.startsWith('//'))
  );
}

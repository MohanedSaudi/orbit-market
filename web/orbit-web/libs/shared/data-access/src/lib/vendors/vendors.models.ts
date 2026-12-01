export const MANDATORY_VENDOR_DOCUMENT_TYPES = [
  'CommercialRegistration',
  'TaxCard',
  'NationalId',
  'BankAccountProof',
] as const;

export type VendorDocumentType =
  (typeof MANDATORY_VENDOR_DOCUMENT_TYPES)[number];

export interface SubmitApplicationDocumentRequest {
  readonly documentType: VendorDocumentType | string;
  readonly fileName: string;
  readonly storageKey: string;
  readonly contentType: string;
}

export interface SubmitVendorApplicationRequest {
  readonly businessName: string;
  readonly businessNameAr: string | null;
  readonly documents: readonly SubmitApplicationDocumentRequest[];
}

export interface SubmitVendorApplicationResponse {
  readonly applicationId: string;
}

export interface ApplicationDocumentDto {
  readonly documentType: string;
  readonly fileName: string;
  readonly storageKey: string;
  readonly contentType: string;
  readonly uploadedAt: string;
}

export interface VendorApplicationDto {
  readonly id: string;
  readonly applicantUserId: string;
  readonly businessName: string;
  readonly businessNameAr: string | null;
  readonly status: string;
  readonly documents: readonly ApplicationDocumentDto[];
  readonly submittedAt: string | null;
  readonly reviewedAt: string | null;
  readonly reviewedByUserId: string | null;
  readonly rejectionReason: string | null;
  readonly approvedStoreId: string | null;
}

export interface ApproveApplicationResponse {
  readonly storeId: string;
}

export interface RejectApplicationRequest {
  readonly reason: string;
}

export interface ListPendingApplicationsParams {
  readonly limit?: number;
  readonly cursorCreatedAt?: string;
  readonly cursorId?: string;
}

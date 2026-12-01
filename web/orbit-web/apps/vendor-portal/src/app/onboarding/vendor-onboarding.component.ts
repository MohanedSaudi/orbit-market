import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  signal,
} from '@angular/core';
import {
  extractProblemDetails,
  MANDATORY_VENDOR_DOCUMENT_TYPES,
  SubmitApplicationDocumentRequest,
  VendorDocumentType,
  VendorsApiClient,
} from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import {
  documentLabelKey,
  OnboardingTranslationKey,
  translateOnboarding,
} from './onboarding.translations';

@Component({
  selector: 'orbit-vendor-onboarding',
  standalone: true,
  templateUrl: './vendor-onboarding.component.html',
  styleUrl: './vendor-onboarding.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class VendorOnboardingComponent {
  private readonly vendorsApi = inject(VendorsApiClient);
  private readonly localeService = inject(LocaleService);

  readonly documentTypes = MANDATORY_VENDOR_DOCUMENT_TYPES;
  readonly locale = this.localeService.locale;
  readonly isRtl = this.localeService.isRtl;

  readonly businessName = signal('');
  readonly businessNameAr = signal('');
  readonly selectedDocuments = signal<
    Partial<Record<VendorDocumentType, SubmitApplicationDocumentRequest>>
  >({});

  readonly submitting = signal(false);
  readonly submittedApplicationId = signal<string | null>(null);
  readonly documentErrors = signal<Partial<Record<string, readonly string[]>>>(
    {},
  );
  readonly formError = signal<string | null>(null);

  readonly hasSubmitted = computed(
    () => this.submittedApplicationId() !== null,
  );

  t(key: OnboardingTranslationKey): string {
    return translateOnboarding(this.locale(), key);
  }

  docLabel(docType: VendorDocumentType): string {
    return this.t(documentLabelKey(docType));
  }

  selectedFile(
    docType: VendorDocumentType,
  ): SubmitApplicationDocumentRequest | undefined {
    return this.selectedDocuments()[docType];
  }

  errorsForDocument(docType: VendorDocumentType): readonly string[] {
    return this.documentErrors()[docType] ?? [];
  }

  onBusinessNameInput(event: Event): void {
    const target = event.target as HTMLInputElement;
    this.businessName.set(target.value);
  }

  onBusinessNameArInput(event: Event): void {
    const target = event.target as HTMLInputElement;
    this.businessNameAr.set(target.value);
  }

  onFileSelected(docType: VendorDocumentType, event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) {
      return;
    }

    const entry: SubmitApplicationDocumentRequest = {
      documentType: docType,
      fileName: file.name,
      storageKey: `onboarding/${docType}/${file.name}`,
      contentType: file.type || 'application/octet-stream',
    };

    this.selectedDocuments.update((current) => ({
      ...current,
      [docType]: entry,
    }));

    this.clearDocumentError(docType);
  }

  removeDocument(docType: VendorDocumentType): void {
    this.selectedDocuments.update((current) => {
      const next = { ...current };
      delete next[docType];
      return next;
    });
  }

  submit(event: Event): void {
    event.preventDefault();
    if (this.submitting()) {
      return;
    }

    this.submitting.set(true);
    this.formError.set(null);
    this.documentErrors.set({});

    const documents: SubmitApplicationDocumentRequest[] = [];
    const currentDocs = this.selectedDocuments();
    for (const docType of this.documentTypes) {
      const doc = currentDocs[docType];
      if (doc) {
        documents.push(doc);
      }
    }

    const trimmedAr = this.businessNameAr().trim();
    this.vendorsApi
      .submitApplication({
        businessName: this.businessName().trim(),
        businessNameAr: trimmedAr.length > 0 ? trimmedAr : null,
        documents,
      })
      .subscribe({
        next: (response) => {
          this.submittedApplicationId.set(response.applicationId);
          this.submitting.set(false);
        },
        error: (err: unknown) => {
          const problem = extractProblemDetails(err);
          if (problem?.errors) {
            this.documentErrors.set(problem.errors);
            this.formError.set(
              problem.detail ?? this.t('onboarding.validationSummary'),
            );
          } else {
            this.formError.set(
              problem?.detail ?? this.t('onboarding.genericError'),
            );
          }
          this.submitting.set(false);
        },
      });
  }

  resetForm(): void {
    this.submittedApplicationId.set(null);
    this.businessName.set('');
    this.businessNameAr.set('');
    this.selectedDocuments.set({});
    this.documentErrors.set({});
    this.formError.set(null);
  }

  private clearDocumentError(docType: VendorDocumentType): void {
    this.documentErrors.update((current) => {
      if (!(docType in current)) {
        return current;
      }
      const next = { ...current };
      delete next[docType];
      return next;
    });
  }
}

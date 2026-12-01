import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { VendorsApiClient } from './vendors-api.client';
import {
  ApproveApplicationResponse,
  SubmitVendorApplicationRequest,
  SubmitVendorApplicationResponse,
  VendorApplicationDto,
} from './vendors.models';

describe('VendorsApiClient', () => {
  let api: VendorsApiClient;
  let httpTesting: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(VendorsApiClient);
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('submits vendor application to POST /bff/api/v1/vendors/applications with credentials', () => {
    const payload: SubmitVendorApplicationRequest = {
      businessName: 'Cairo Crafts',
      businessNameAr: 'حرف القاهرة',
      documents: [
        {
          documentType: 'CommercialRegistration',
          fileName: 'cr.pdf',
          storageKey: 'onboarding/CommercialRegistration/cr.pdf',
          contentType: 'application/pdf',
        },
      ],
    };
    let result: SubmitVendorApplicationResponse | undefined;

    api.submitApplication(payload).subscribe((response) => {
      result = response;
    });

    const req = httpTesting.expectOne('/bff/api/v1/vendors/applications');
    expect(req.request.method).toBe('POST');
    expect(req.request.withCredentials).toBe(true);
    expect(req.request.body).toEqual(payload);
    req.flush(
      { applicationId: 'app-123' },
      { status: 201, statusText: 'Created' },
    );

    expect(result).toEqual({ applicationId: 'app-123' });
  });

  it('fetches a vendor application from GET /bff/api/v1/vendors/applications/{id}', () => {
    let result: VendorApplicationDto | undefined;
    const mockApp: VendorApplicationDto = {
      id: 'app-123',
      applicantUserId: 'user-1',
      businessName: 'Cairo Crafts',
      businessNameAr: 'حرف القاهرة',
      status: 'Pending',
      documents: [],
      submittedAt: '2026-12-01T10:00:00Z',
      reviewedAt: null,
      reviewedByUserId: null,
      rejectionReason: null,
      approvedStoreId: null,
    };

    api.getApplication('app-123').subscribe((response) => {
      result = response;
    });

    const req = httpTesting.expectOne(
      '/bff/api/v1/vendors/applications/app-123',
    );
    expect(req.request.method).toBe('GET');
    expect(req.request.withCredentials).toBe(true);
    req.flush(mockApp);

    expect(result).toEqual(mockApp);
  });

  it('lists pending vendor applications from GET /bff/api/v1/vendors/applications/pending', () => {
    let result: readonly VendorApplicationDto[] | undefined;

    api.listPendingApplications({ limit: 25 }).subscribe((items) => {
      result = items;
    });

    const req = httpTesting.expectOne(
      (request) =>
        request.url === '/bff/api/v1/vendors/applications/pending' &&
        request.params.get('limit') === '25',
    );
    expect(req.request.method).toBe('GET');
    expect(req.request.withCredentials).toBe(true);
    req.flush([]);

    expect(result).toEqual([]);
  });

  it('approves a vendor application via POST /bff/api/v1/vendors/applications/{id}/approve', () => {
    let result: ApproveApplicationResponse | undefined;

    api.approveApplication('app-123').subscribe((response) => {
      result = response;
    });

    const req = httpTesting.expectOne(
      '/bff/api/v1/vendors/applications/app-123/approve',
    );
    expect(req.request.method).toBe('POST');
    expect(req.request.withCredentials).toBe(true);
    expect(req.request.body).toEqual({});
    req.flush({ storeId: 'store-999' });

    expect(result).toEqual({ storeId: 'store-999' });
  });

  it('rejects a vendor application via POST /bff/api/v1/vendors/applications/{id}/reject', () => {
    let completed = false;

    api.rejectApplication('app-123', 'Expired tax card').subscribe({
      complete: () => {
        completed = true;
      },
    });

    const req = httpTesting.expectOne(
      '/bff/api/v1/vendors/applications/app-123/reject',
    );
    expect(req.request.method).toBe('POST');
    expect(req.request.withCredentials).toBe(true);
    expect(req.request.body).toEqual({ reason: 'Expired tax card' });
    req.flush(null, { status: 204, statusText: 'No Content' });

    expect(completed).toBe(true);
  });
});

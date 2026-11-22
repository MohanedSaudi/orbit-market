# Stories: Vendors

## US-VEN-04 [R2] As a vendor, I want clear tier criteria and a grace month, so that I can plan.

Modules: Vendors

- Given a vendor below Silver criteria, when the monthly job runs, then they keep the tier for one more month and are warned

Tasks:
- VEN-052 Vendors: RecalculateTiers domain behavior and unit tests (STANDARD, S23, R2)
- VEN-053 Vendors: RecalculateTiers command, handler, validator (STANDARD, S23, R2)
- VEN-054 Vendors: RecalculateTiers endpoint, request and integration test (CHEAP, S23, R2)

## US-VEN-01 [R1] As a prospective vendor, I want to submit my business documents, so that I can be approved to sell.

Modules: Vendors, Notifications

- Given complete documents, when I submit, then the application is Pending and reviewers are notified
- Given a mandatory document is missing, when I submit, then the response lists each missing item as ProblemDetails

Tasks:
- VEN-006 Vendors: SubmitVendorApplication domain behavior and unit tests (STANDARD, S6, R1)
- VEN-007 Vendors: SubmitVendorApplication command, handler, validator (STANDARD, S6, R1)
- VEN-008 Vendors: SubmitVendorApplication endpoint, request and integration test (CHEAP, S6, R1)

## US-VEN-02 [R1] As an admin, I want to approve or reject an application with a reason, so that vendors are vetted and informed.

Modules: Vendors, Identity

- Given a pending application, when I approve, then a Store exists, the owner gets the VendorOwner role and receives an email

Tasks:
- VEN-009 Vendors: ApproveApplication domain behavior and unit tests (STANDARD, S6, R1)
- VEN-010 Vendors: ApproveApplication command, handler, validator (STANDARD, S6, R1)
- VEN-011 Vendors: ApproveApplication endpoint, request and integration test (CHEAP, S6, R1)
- VEN-012 Vendors: RejectApplication domain behavior and unit tests (STANDARD, S6, R1)
- VEN-013 Vendors: RejectApplication command, handler, validator (STANDARD, S6, R1)
- VEN-014 Vendors: RejectApplication endpoint, request and integration test (CHEAP, S6, R1)

## US-VEN-03 [R2] As a vendor, I want a performance tier, so that good service lowers my commission.

Modules: Vendors

- Given monthly metrics, when the tier job runs, then new orders use the new rate and existing orders keep their snapshot

Tasks:
- VEN-052 Vendors: RecalculateTiers domain behavior and unit tests (STANDARD, S23, R2)
- VEN-053 Vendors: RecalculateTiers command, handler, validator (STANDARD, S23, R2)
- VEN-054 Vendors: RecalculateTiers endpoint, request and integration test (CHEAP, S23, R2)


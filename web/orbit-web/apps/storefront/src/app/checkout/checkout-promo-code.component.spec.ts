import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ProblemDetailsResponse } from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { CheckoutPromoCodeComponent } from './checkout-promo-code.component';

describe('CheckoutPromoCodeComponent', () => {
  let fixture: ComponentFixture<CheckoutPromoCodeComponent>;
  let component: CheckoutPromoCodeComponent;

  beforeEach(async () => {
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [CheckoutPromoCodeComponent],
      providers: [LocaleService],
    }).compileComponents();

    fixture = TestBed.createComponent(CheckoutPromoCodeComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('emits trimmed uppercase coupon code when applied', () => {
    const appliedSpy = vi.fn();
    component.applyCode.subscribe(appliedSpy);

    const input: HTMLInputElement = fixture.nativeElement.querySelector(
      '[data-testid="promo-code-input"]',
    );
    input.value = '  save20  ';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    const applyBtn: HTMLButtonElement = fixture.nativeElement.querySelector(
      '[data-testid="promo-code-apply"]',
    );
    applyBtn.click();
    fixture.detectChanges();

    expect(appliedSpy).toHaveBeenCalledWith('SAVE20');
  });

  it('emits clearCode when clear button is clicked', () => {
    const clearSpy = vi.fn();
    component.clearCode.subscribe(clearSpy);
    fixture.componentRef.setInput('appliedCode', 'SAVE20');
    fixture.detectChanges();

    const clearBtn: HTMLButtonElement = fixture.nativeElement.querySelector(
      '[data-testid="promo-code-clear"]',
    );
    clearBtn.click();

    expect(clearSpy).toHaveBeenCalledTimes(1);
  });

  it('renders ProblemDetails refusal banner when refusalProblem is provided', () => {
    const refusal: ProblemDetailsResponse = {
      title: 'Coupon refused',
      status: 422,
      detail: 'Minimum basket amount not met for SAVE20.',
    };
    fixture.componentRef.setInput('refusalProblem', refusal);
    fixture.detectChanges();

    const banner: HTMLElement | null = fixture.nativeElement.querySelector(
      '[data-testid="promo-code-refusal"]',
    );
    expect(banner?.textContent).toContain(
      'Minimum basket amount not met for SAVE20.',
    );
  });
});

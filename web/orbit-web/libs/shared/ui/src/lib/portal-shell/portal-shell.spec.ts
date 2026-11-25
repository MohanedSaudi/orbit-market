import { DOCUMENT } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { PortalShell } from './portal-shell';

describe('PortalShell', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [PortalShell],
    }).compileComponents();
  });

  it('renders translated portal title and toggles locale direction on click', async () => {
    const fixture = TestBed.createComponent(PortalShell);
    fixture.componentRef.setInput('titleKey', 'storefront.title');
    fixture.componentRef.setInput('subtitleKey', 'storefront.subtitle');
    await fixture.whenStable();

    const doc = TestBed.inject(DOCUMENT);
    const compiled = fixture.nativeElement as HTMLElement;

    expect(compiled.querySelector('h1')?.textContent).toContain('متجر أوربت');
    expect(doc.documentElement.dir).toBe('rtl');
    expect(doc.documentElement.lang).toBe('ar-EG');

    const toggleButton = compiled.querySelector<HTMLButtonElement>(
      '[data-testid="locale-toggle"]',
    );
    expect(toggleButton).not.toBeNull();
    toggleButton?.click();
    await fixture.whenStable();

    expect(compiled.querySelector('h1')?.textContent).toContain(
      'Orbit Storefront',
    );
    expect(doc.documentElement.dir).toBe('ltr');
    expect(doc.documentElement.lang).toBe('en');
  });
});

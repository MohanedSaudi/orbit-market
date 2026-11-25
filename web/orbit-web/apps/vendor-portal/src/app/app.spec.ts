import { DOCUMENT } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { App } from './app';

describe('Vendor Portal App', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
    }).compileComponents();
  });

  it('renders vendor portal shell in ar-EG RTL and toggles cleanly to en LTR', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();

    const doc = TestBed.inject(DOCUMENT);
    const compiled = fixture.nativeElement as HTMLElement;

    expect(doc.documentElement.lang).toBe('ar-EG');
    expect(doc.documentElement.dir).toBe('rtl');
    expect(compiled.querySelector('h1')?.textContent).toContain(
      'بوابة البائعين',
    );

    compiled
      .querySelector<HTMLButtonElement>('[data-testid="locale-toggle"]')
      ?.click();
    await fixture.whenStable();

    expect(doc.documentElement.lang).toBe('en');
    expect(doc.documentElement.dir).toBe('ltr');
    expect(compiled.querySelector('h1')?.textContent).toContain(
      'Vendor Portal',
    );
  });
});

import { screen, within } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { NAV_ITEMS, PORTAL_ENTRY, SECTIONS, navHelpId } from '../lib/navigation';
import { renderApp } from '../test/renderApp';

/**
 * Contextual help on the menu (#136).
 *
 * The client asked for a pop-up on every menu entry explaining what the section is for, in his own words,
 * reachable with the mouse **and** with the keyboard. These tests pin the three things that can silently
 * rot: that every destination has copy, that the rendered text is the one in the central map, and that the
 * description reaches assistive technology without hovering anything.
 */
function renderShell(route = '/documents') {
  return renderApp({ route });
}

describe('Navigation contextual help', () => {
  it('gives every destination its own sentence in the central map', () => {
    const entries = [...NAV_ITEMS, PORTAL_ENTRY];

    expect(entries.length).toBeGreaterThan(0);

    for (const entry of entries) {
      expect(entry.menuHelp, `${entry.label} has no tooltip text`).toBeTruthy();
      expect(entry.menuHelp.trim().length, `${entry.label}: the tooltip is too short to be useful`).toBeGreaterThan(10);
      expect(entry.menuHelp.endsWith('.'), `${entry.label}: the tooltip should be a sentence`).toBe(true);
    }

    const ids = entries.map((entry) => navHelpId(entry.to));
    expect(new Set(ids).size, 'two destinations share a description id').toBe(ids.length);
  });

  it('renders the description of every visible entry, and it is the mapped text', async () => {
    renderShell();
    await screen.findByRole('heading', { name: 'Documentos' });

    const nav = screen.getByRole('navigation', { name: 'Secciones' });
    const described: string[] = [];

    for (const entry of [...NAV_ITEMS, PORTAL_ENTRY]) {
      const link = within(nav).queryByRole('link', { name: entry.label });
      if (link === null) {
        // Hidden by capability: a destination the caller cannot use needs no description.
        continue;
      }

      described.push(entry.label);
      expect(link).toHaveAccessibleName(entry.label);
      expect(link.getAttribute('aria-describedby')).toBe(navHelpId(entry.to));
      expect(document.getElementById(navHelpId(entry.to))?.textContent).toBe(entry.menuHelp);
    }

    // The fake session holds the read capabilities for the operational sections, so the loop above is not
    // passing vacuously.
    expect(described).toContain('Documentos');
    expect(described).toContain('Bitácora');
    expect(described).toContain('Portal público');
  });

  it('gives the keyboard user the description on focus, without hovering', async () => {
    const { user } = renderShell();
    await screen.findByRole('heading', { name: 'Documentos' });

    const link = screen.getByRole('link', { name: 'Documentos' });

    // Real keyboard navigation rather than element.focus(): React listens for focusin, and a programmatic
    // focus does not produce the sequence a keyboard user generates.
    let reached = false;
    for (let step = 0; step < 20 && !reached; step += 1) {
      await user.tab();
      reached = document.activeElement === link;
    }

    expect(reached, 'the keyboard never reached the Documentos entry').toBe(true);

    // What a screen reader reads comes from aria-describedby, which is present whatever the tooltip is
    // doing. MUI's visual popup on focus is gated on :focus-visible, which jsdom does not implement, so
    // this test pins the accessible description and the hover test above covers the visual popup.
    const describedBy = link.getAttribute('aria-describedby');
    expect(describedBy).not.toBeNull();
    expect(document.getElementById(describedBy ?? '')?.textContent).toBe(SECTIONS.documents.menuHelp);
  });

  it('shows the tooltip on hover', async () => {
    const { user } = renderShell();
    await screen.findByRole('heading', { name: 'Documentos' });

    await user.hover(screen.getByRole('link', { name: 'Comparación' }));

    const tooltip = await screen.findByRole('tooltip');
    expect(tooltip).toHaveTextContent(SECTIONS.comparison.menuHelp);
  });

  it('keeps the link name as the label, so the tooltip describes instead of replacing it', async () => {
    renderShell();
    await screen.findByRole('heading', { name: 'Documentos' });

    const link = screen.getByRole('link', { name: 'Biblioteca legal' });

    // The tooltip must not become the accessible name: a screen reader announces "Biblioteca legal" first
    // and the explanation as the description.
    expect(link).toHaveAccessibleName('Biblioteca legal');
    expect(link).not.toHaveAccessibleName(SECTIONS.legal.menuHelp);
  });
});

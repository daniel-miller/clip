/**
 * Shared control styling, kept out of the component files that use it.
 *
 * These live in their own module because a file that exports both components and constants loses
 * fast refresh - editing the constant reloads the module rather than re-rendering the tree.
 */

/** Every input, select, and text box in a search toolbar. */
export const CONTROL_CLASS =
  "border-border bg-card focus-visible:ring-primary h-10 rounded-lg border px-3 text-sm focus-visible:ring-2 focus-visible:outline-none";

/**
 * Rows a grid shows. Not a default - the only value.
 *
 * Twenty-five, matching the API's own page size for dispatches, so a grid that renders before its
 * first response and one that renders after it show the same number of rows. There is no
 * rows-per-page select: a page of results is meant to be read, and if twenty-five is the wrong
 * number it is the wrong number here rather than per grid.
 */
export const PAGE_SIZE = 25;

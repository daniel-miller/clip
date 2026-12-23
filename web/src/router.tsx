import { createBrowserRouter, redirect } from "react-router";
import { RouteError } from "./components/PageState";
import { Shell } from "./components/Shell";
import { ClientPage } from "./routes/ClientPage";
import { ClientsPage } from "./routes/ClientsPage";
import { CouriersPage } from "./routes/CouriersPage";
import { DashboardPage } from "./routes/DashboardPage";
import { DispatchPage } from "./routes/DispatchPage";
import { DispatchesPage } from "./routes/DispatchesPage";
import { EventPage } from "./routes/EventPage";
import { EventsPage } from "./routes/EventsPage";
import { NotFoundPage } from "./routes/NotFoundPage";
import { SettingsPage } from "./routes/SettingsPage";
import { ShreddedPage } from "./routes/ShreddedPage";
import { SystemPage } from "./routes/SystemPage";

export const router = createBrowserRouter([
  {
    path: "/",
    element: <Shell />,
    // A page that throws is caught twice over. The inner boundary keeps the sidebar and shows the
    // error where the page would have been; the outer one catches the shell itself.
    errorElement: <RouteError />,
    children: [
      {
        errorElement: <RouteError />,
        children: [
          { index: true, element: <DashboardPage /> },
          { path: "mailouts", element: <DispatchesPage /> },
          { path: "mailouts/:dispatchId", element: <DispatchPage /> },
          { path: "events", element: <EventsPage /> },
          { path: "events/:eventId", element: <EventPage /> },
          { path: "shredded", element: <ShreddedPage /> },
          { path: "apps", element: <ClientsPage /> },
          { path: "apps/:handle", element: <ClientPage /> },
          // What these pages were called before 2026-12-23, for saved links.
          { path: "clients", loader: () => redirect("/apps") },
          {
            path: "clients/:handle",
            loader: ({ params }) => redirect(`/apps/${encodeURIComponent(params.handle ?? "")}`),
          },
          {
            path: "dispatches",
            loader: ({ request }) => redirect(`/mailouts${new URL(request.url).search}`),
          },
          {
            path: "dispatches/:dispatchId",
            loader: ({ params }) =>
              redirect(`/mailouts/${encodeURIComponent(params.dispatchId ?? "")}`),
          },
          { path: "couriers", element: <CouriersPage /> },
          { path: "about", element: <SystemPage /> },
          { path: "settings", element: <SettingsPage /> },
          { path: "*", element: <NotFoundPage /> },
        ],
      },
    ],
  },
]);

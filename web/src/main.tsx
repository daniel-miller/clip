import React from "react";
import ReactDOM from "react-dom/client";
import { QueryClientProvider } from "@tanstack/react-query";
import { RouterProvider } from "react-router";
import "@fontsource-variable/inter";
import "@fontsource-variable/geist-mono";
// Font Awesome Pro: core plus only the styles in use. Sharp Regular is the app default;
// Sharp Solid is for small filled glyphs; Brands is for the GitHub mark in the help menu.
import "@fortawesome/fontawesome-pro/css/fontawesome.min.css";
import "@fortawesome/fontawesome-pro/css/sharp-regular.min.css";
import "@fortawesome/fontawesome-pro/css/sharp-solid.min.css";
import "@fortawesome/fontawesome-pro/css/brands.min.css";
import { router } from "./router";
import { queryClient } from "./lib/queryClient";
import { TooltipProvider } from "./components/ui/tooltip";
import "./styles/globals.css";

ReactDOM.createRoot(document.getElementById("root")!).render(
  <React.StrictMode>
    <QueryClientProvider client={queryClient}>
      <TooltipProvider delayDuration={200}>
        <RouterProvider router={router} />
      </TooltipProvider>
    </QueryClientProvider>
  </React.StrictMode>,
);

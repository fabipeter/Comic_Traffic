import React, { useState } from "react";
import "./Banner.css";
import { observer } from "mobx-react-lite";
import { useStore } from "../../app/stores/store";

const Banner = () => {
  const { ratingStore } = useStore();
  const [searchInput, setSearchInput] = useState("");

  const scrollToExplorer = () => {
    const catalogEl = document.getElementById("ct-catalog-explorer");
    if (catalogEl) {
      catalogEl.scrollIntoView({ behavior: "smooth", block: "start" });
    }
  };

  const handleSearch = async (e: React.FormEvent) => {
    e.preventDefault();
    ratingStore.setCategory("All");
    ratingStore.setSearchQuery(searchInput);
    if (searchInput.trim().length >= 2) {
      await ratingStore.executeLiveMultiApiSearch(searchInput);
    }
    setTimeout(scrollToExplorer, 60);
  };

  return (
    <header className="banner">
      <div className="banner__ambient_glow" aria-hidden="true" />

      <div className="banner__contents">
        <div className="ct-banner-inner">
          <span className="ct-banner-eyebrow">Community &amp; Critic Consensus</span>

          <h1
            data-uia="nmhp-card-hero-text-title"
            className="ct-banner-main-title"
          >
            Cumulative community ratings for comics, movies, shows, books &amp;
            games.
          </h1>

          <p className="ct-banner-subtitle">
            Comic Traffic brings together top review sites and community voices
            into one clear cumulative score&mdash;making it easy to search
            titles, compare favorites side by side, and find what to enjoy next.
          </p>

          <form onSubmit={handleSearch} className="ct-hero-search-form">
            <input
              type="text"
              aria-label="Search comics, movies, TV shows, books, or games"
              placeholder="Search a comic, movie, TV show, book, or game..."
              value={searchInput}
              onChange={(e) => {
                setSearchInput(e.target.value);
                ratingStore.setSearchQuery(e.target.value);
              }}
              className="ct-hero-search-input"
            />
            <button type="submit" className="ct-hero-search-btn">
              {ratingStore.isSearchInProgress ? "Searching..." : "Search"}
            </button>
          </form>

          <div className="ct-banner-action-row">
            <button
              type="button"
              className="ct-banner-ghost-btn"
              onClick={scrollToExplorer}
            >
              Browse Top Rated
            </button>
            <button
              type="button"
              className="ct-banner-ghost-btn"
              onClick={() => ratingStore.setCompareModalOpen(true)}
            >
              Compare Titles
            </button>
          </div>
        </div>
      </div>
    </header>
  );
};

export default observer(Banner);

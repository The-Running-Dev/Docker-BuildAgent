import React from 'react';
import Link from '@docusaurus/Link';
import Heading from '@theme/Heading';

/**
 * The 404 content for this site. The template's own 404 component links to
 * /demos, which this site does not have, so docusaurus.config.ts swaps this
 * component in for it.
 */
export default function NotFound(): React.JSX.Element {
  return (
    <main className="container margin-vert--xl">
      <div className="row">
        <div className="col col--6 col--offset-3 text--center">
          <Heading as="h1">Page not found</Heading>
          <p>The page you asked for does not exist or has moved.</p>
          <div className="button-group">
            <Link className="button button--primary" to="/">
              Home
            </Link>{' '}
            <Link className="button button--secondary" to="/docs">
              Documentation
            </Link>
          </div>
        </div>
      </div>
    </main>
  );
}

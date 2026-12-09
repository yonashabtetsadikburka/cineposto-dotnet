// The tests of this project start real servers (the site and a fake Api) on ports of this machine. Run in parallel,
// one request in a few hundred waited about ten seconds on Windows, until the timeout of the site, and the page answered
// 503; one class at a time, the whole suite takes a few seconds and never failed. The cause was not found, so the
// classes run one after the other.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

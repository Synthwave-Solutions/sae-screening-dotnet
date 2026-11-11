Check this project against every criterion of Annexure A, the exclusion list.

Project
$project

Customer and parent company
$entities

Annexure A (version $version)
$criteria

For each criterion that applies, return it with the reason and the words in the project information that
support it. A criterion applies only if the project information supports it; do not infer activities that are
not stated. If the information is too thin to judge a criterion that could plausibly apply, return it with
applies = false and say in `to_confirm` what the representative should check.

# Project workflow

JellBell's New Project screen follows the sequence in [Unity Hub's project creation guide](https://docs.unity.com/en-us/hub/project-create): select an installed editor, select a compatible template, name it, choose its parent folder, and create it. The Hub stores the selected editor version on the project and adds the project to the recent list.

JellBell creates a project folder only after validating the inputs, and will not replace an existing folder. Named template starter scenes and settings belong to your new project, not to the original template. The version pinned at creation can be changed through the Hub, subject to the template's minimum version.

The [Unity manual's asset workflow](https://docs.unity.com/en-us/engine/6000.7/manual/assets-and-media/asset-workflow) distinguishes source assets from derived files. JellBell stores source folders and settings directly in the project. The Project pane can browse them, and **Project → New Folder** makes a subfolder in Assets, Scenes, or Scripts. **File → Save Scene Copy** writes a second scene into Scenes without overwriting the active one.

This is JellBell's own project format and renderer. Unity pipelines, Unity packages, Unity scripts, and organization or version-control sign-in aren’t replicated by this screen.

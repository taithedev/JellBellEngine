using System.Drawing;
using JellBell.HubCore;

namespace JellBell.Hub;

internal sealed class NewProjectDialog : Form
{
    static readonly Color Bg=Color.FromArgb(16,17,27), PanelBg=Color.FromArgb(24,27,41), Card=Color.FromArgb(32,38,57),
        Selected=Color.FromArgb(58,52,99), TextColor=Color.FromArgb(243,244,253), Muted=Color.FromArgb(175,186,211),
        Accent=Color.FromArgb(190,175,255), Border=Color.FromArgb(58,70,99);
    readonly ComboBox editors=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=280,DisplayMember=nameof(EditorChoice.Label),AccessibleName="Installed editor version"};
    readonly ComboBox categories=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=122,AccessibleName="Template category"};
    readonly TextBox search=new(){PlaceholderText="Search templates",Dock=DockStyle.Fill,AccessibleName="Search templates"};
    readonly TextBox projectName=new(){Text="My JellBell Game",Dock=DockStyle.Fill,AccessibleName="Project name",MaxLength=48};
    readonly TextBox location=new(){Dock=DockStyle.Fill,AccessibleName="Project parent location"};
    readonly FlowLayoutPanel cards=new(){Dock=DockStyle.Fill,FlowDirection=FlowDirection.LeftToRight,WrapContents=true,AutoScroll=true,Padding=new Padding(2,10,2,8)};
    readonly Label detailsTitle=LabelFor("Choose a template",17,true);
    readonly Label detailsCategory=LabelFor("",9,true);
    readonly Label description=LabelFor("");
    readonly Label detailVersion=LabelFor("");
    readonly Label destination=LabelFor("");
    readonly Label footerMessage=LabelFor("");
    readonly CheckBox open=new(){Text="Open in editor after creating",Checked=true,AutoSize=true,AccessibleName="Open in editor after creating"};
    readonly Button create=ButtonFor("Create Project",true);
    readonly Dictionary<string,Button> tiles=new();
    ProjectTemplate? selected;
    bool rendering;
    public LocalProject? CreatedProject {get;private set;}
    public bool LaunchAfterCreate=>open.Checked;
    public NewProjectDialog(IReadOnlyList<EditorChoice> installed,string? preferred,string initialParent)
    {
        Text="JellBell Hub · New Project";MinimumSize=new(890,595);Size=new(1030,665);StartPosition=FormStartPosition.CenterParent;
        BackColor=Bg;ForeColor=TextColor;Font=new("Segoe UI",10);AutoScaleMode=AutoScaleMode.Dpi;
        var root=Table(1,3);root.Padding=new(18,12,18,12);
        root.RowStyles.Add(new(SizeType.Absolute,100));root.RowStyles.Add(new(SizeType.Percent,100));root.RowStyles.Add(new(SizeType.Absolute,54));
        Controls.Add(root);
        var head=Table(2,2);head.ColumnStyles.Add(new(SizeType.Percent,100));head.ColumnStyles.Add(new(SizeType.AutoSize));
        head.RowStyles.Add(new(SizeType.Absolute,50));head.RowStyles.Add(new(SizeType.Absolute,40));
        var heading=LabelFor("New project",25,true);heading.ForeColor=Accent;
        head.Controls.Add(heading,0,0);
        var editorLabel=LabelFor("Installed editor",9,true);editorLabel.ForeColor=Muted;editorLabel.TextAlign=ContentAlignment.MiddleRight;
        head.Controls.Add(editorLabel,1,0);
        var tag=LabelFor("JELLBELL ENGINE  /  PROJECT WORKSPACE",9,true);tag.ForeColor=Muted;
        head.Controls.Add(tag,0,1);head.Controls.Add(editors,1,1);
        root.Controls.Add(head,0,0);

        var body=Table(2,1);body.ColumnStyles.Add(new(SizeType.Percent,62));body.ColumnStyles.Add(new(SizeType.Percent,38));root.Controls.Add(body,0,1);
        var catalog=Table(1,3);catalog.Padding=new(8,9,12,0);catalog.RowStyles.Add(new(SizeType.Absolute,32));
        catalog.RowStyles.Add(new(SizeType.Absolute,35));catalog.RowStyles.Add(new(SizeType.Percent,100));
        var catalogTitle=LabelFor("Templates",16,true);catalog.Controls.Add(catalogTitle,0,0);
        var filters=Table(2,1);filters.ColumnStyles.Add(new(SizeType.Absolute,130));filters.ColumnStyles.Add(new(SizeType.Percent,100));
        filters.Controls.Add(categories,0,0);filters.Controls.Add(search,1,0);catalog.Controls.Add(filters,0,1);
        catalog.Controls.Add(cards,0,2);body.Controls.Add(catalog,0,0);

        var info=Table(1,11);info.BackColor=PanelBg;info.Padding=new(14);body.Controls.Add(info,1,0);
        foreach(var height in new[]{25,37,54,28,25,34,23,34,43,34})info.RowStyles.Add(new(SizeType.Absolute,height));
        info.RowStyles.Add(new(SizeType.Percent,100));
        detailsCategory.ForeColor=Accent;
        description.ForeColor=Muted;detailVersion.ForeColor=Muted;destination.ForeColor=Muted;
        info.Controls.Add(detailsCategory,0,0);info.Controls.Add(detailsTitle,0,1);info.Controls.Add(description,0,2);
        info.Controls.Add(detailVersion,0,3);info.Controls.Add(LabelFor("Project name",10,true),0,4);info.Controls.Add(projectName,0,5);
        info.Controls.Add(LabelFor("Location",10,true),0,6);
        var loc=Table(2,1);loc.ColumnStyles.Add(new(SizeType.Percent,100));loc.ColumnStyles.Add(new(SizeType.Absolute,86));
        var browse=ButtonFor("Browse…");browse.Dock=DockStyle.Fill;browse.Click+=(_,_)=>Browse();
        loc.Controls.Add(location,0,0);loc.Controls.Add(browse,1,0);info.Controls.Add(loc,0,7);
        info.Controls.Add(destination,0,8);info.Controls.Add(open,0,9);

        var bottom=Table(2,1);bottom.ColumnStyles.Add(new(SizeType.Percent,100));bottom.ColumnStyles.Add(new(SizeType.AutoSize));
        bottom.Padding=new(0,7,0,0);footerMessage.ForeColor=Muted;bottom.Controls.Add(footerMessage,0,0);
        var nav=new FlowLayoutPanel{FlowDirection=FlowDirection.LeftToRight,AutoSize=true,WrapContents=false,Dock=DockStyle.Fill};
        var cancel=ButtonFor("Cancel");cancel.DialogResult=DialogResult.Cancel;
        nav.Controls.Add(cancel);nav.Controls.Add(create);bottom.Controls.Add(nav,1,0);root.Controls.Add(bottom,0,2);
        CancelButton=cancel;AcceptButton=create;
        foreach(var box in new[]{search,projectName,location}){box.BackColor=Card;box.ForeColor=TextColor;box.BorderStyle=BorderStyle.FixedSingle;}
        foreach(var box in new[]{editors,categories}){box.BackColor=Card;box.ForeColor=TextColor;box.FlatStyle=FlatStyle.Flat;}
        categories.Items.AddRange(new object[]{"All templates","Core","Samples"});categories.SelectedIndex=0;
        location.Text=initialParent;
        var choices=installed.Where(e=>e.Available&&e.Version is not null).GroupBy(e=>e.Version,StringComparer.OrdinalIgnoreCase)
            .Select(g=>g.First()).ToArray();
        editors.DataSource=choices;
        if(choices.Length>0)
        {
            var index=Array.FindIndex(choices,e=>e.Version==preferred);editors.SelectedIndex=index<0?0:index;
        }
        search.TextChanged+=(_,_)=>RenderCards();
        categories.SelectedIndexChanged+=(_,_)=>RenderCards();
        editors.SelectedIndexChanged+=(_,_)=>RenderCards();
        cards.SizeChanged+=(_,_)=>ResizeCards();
        projectName.TextChanged+=(_,_)=>RefreshDetails();
        location.TextChanged+=(_,_)=>RefreshDetails();
        create.Click+=(_,_)=>Create();
        open.Enabled=choices.Length>0;
        RenderCards();
    }
    static TableLayoutPanel Table(int cols,int rows)=>new(){ColumnCount=cols,RowCount=rows,Dock=DockStyle.Fill,Margin=Padding.Empty};
    static Label LabelFor(string text,float size=10,bool bold=false)=>new(){Text=text,Dock=DockStyle.Fill,AutoEllipsis=true,
        TextAlign=ContentAlignment.MiddleLeft,ForeColor=TextColor,Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular),Margin=new Padding(1,0,1,0)};
    static Button ButtonFor(string text,bool primary=false)
    {
        var button=new Button{Text=text,AutoSize=true,MinimumSize=new(84,35),Margin=new Padding(5,0,0,0),
            Padding=new Padding(7,2,7,2),FlatStyle=FlatStyle.Flat,BackColor=primary?Accent:Card,ForeColor=primary?Bg:TextColor};
        button.FlatAppearance.BorderColor=Border;return button;
    }
    static string Category(ProjectTemplate template)=>template.Id is "blank-3d" or "top-down"?"Core":"Samples";
    void RenderCards()
    {
        if(rendering)return;
        rendering=true;
        cards.SuspendLayout();
        try
        {
            foreach(Control item in cards.Controls.Cast<Control>().ToArray())item.Dispose();
            tiles.Clear();
            var text=search.Text.Trim();
            string category=categories.SelectedItem as string??"All templates";
            var editor=editors.SelectedItem as EditorChoice;
            var matches=ProjectTemplates.All.Where(t=>(category=="All templates"||Category(t)==category)
                &&(text.Length==0||t.Name.Contains(text,StringComparison.OrdinalIgnoreCase)||t.Description.Contains(text,StringComparison.OrdinalIgnoreCase)||t.Id.Contains(text,StringComparison.OrdinalIgnoreCase))
                &&(editor is null||ProjectTemplates.IsCompatible(t,editor.Version))).ToList();
            selected=matches.FirstOrDefault(t=>t.Id==selected?.Id)??matches.FirstOrDefault();
            foreach(var template in matches)
            {
                var tile=ButtonFor(template.Name+"\r\n"+Category(template).ToUpperInvariant());
                tile.TextAlign=ContentAlignment.MiddleLeft;tile.AutoSize=false;tile.Height=88;tile.Margin=new Padding(0,0,8,8);
                tile.AccessibleName=template.Name+" project template";tile.AccessibleDescription=template.Description;
                tile.Click+=(_,_)=>{selected=template;RefreshDetails();};
                tiles.Add(template.Id,tile);cards.Controls.Add(tile);
            }
            if(matches.Count==0)cards.Controls.Add(new Label{Text="No matching compatible templates. Try another search or editor version.",
                ForeColor=Muted,AutoSize=true,Padding=new Padding(5,8,5,8)});
            ResizeCards();RefreshDetails();
        }
        finally{cards.ResumeLayout();rendering=false;}
    }
    void ResizeCards()
    {
        int available=Math.Max(130,cards.ClientSize.Width-24);
        int columns=available>=430?3:available>=280?2:1;
        int width=Math.Clamp(available/columns-9,105,235);
        foreach(var tile in tiles.Values)tile.Width=width;
    }
    void RefreshDetails()
    {
        foreach(var tile in tiles)
        {
            bool active=tile.Key==selected?.Id;
            tile.Value.BackColor=active?Selected:Card;tile.Value.FlatAppearance.BorderColor=active?Accent:Border;
        }
        detailsCategory.Text=selected is null?"TEMPLATE PREVIEW":Category(selected).ToUpperInvariant()+" TEMPLATE";
        detailsTitle.Text=selected?.Name??"No matching template";
        description.Text=selected?.Description??"Choose a compatible template from the left.";
        detailVersion.Text=selected is null?"":$"Requires JellBell Editor v{selected.MinimumEditorVersion} or later";
        var initial=editors.SelectedItem is EditorChoice choice&&selected is not null&&ProjectTemplates.IsCompatible(selected,choice.Version);
        string candidate=projectName.Text.Trim();
        string parent=location.Text.Trim();
        create.Enabled=initial&&candidate.Length>0&&parent.Length>0;
        try
        {
            destination.Text=candidate.Length>0&&parent.Length>0?$"Folder: {Path.Combine(parent,candidate)}":"Choose a name and parent folder.";
        }
        catch(ArgumentException){destination.Text="Enter a valid local parent folder.";}
        footerMessage.Text=editors.Items.Count==0?"No versioned editor found. Use Hub → Editor versions to install or register one.":"Projects and templates are local to this computer.";
    }
    void Browse()
    {
        using var pick=new FolderBrowserDialog{Description="Choose the parent folder for this project",UseDescriptionForTitle=true};
        if(Directory.Exists(location.Text.Trim()))pick.SelectedPath=location.Text.Trim();
        if(pick.ShowDialog(this)==DialogResult.OK)location.Text=pick.SelectedPath;
    }
    void Create()
    {
        if(selected is null||editors.SelectedItem is not EditorChoice editor)return;
        try
        {
            CreatedProject=Projects.Create(location.Text.Trim(),projectName.Text.Trim(),selected.Id,editor);
            DialogResult=DialogResult.OK;
        }
        catch(Exception error)
        {
            footerMessage.Text=error.Message;
            MessageBox.Show(this,error.Message,"Could not create project",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
    }
    internal void VerifySmoke()
    {
        if(ProjectTemplates.All.Count<3||tiles.Count==0||selected is null)throw new InvalidOperationException("No real templates rendered.");
        var expected=selected.Name;
        search.Text=expected;
        if(tiles.Count==0 || selected.Name!=expected)throw new InvalidOperationException("Template search did not preserve a matching tile.");
        search.Text="definitely-no-project-template-match";
        if(tiles.Count!=0||create.Enabled)throw new InvalidOperationException("Empty template search still offers Create.");
        search.Clear();
    }
}

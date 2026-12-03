using UnityEngine;

namespace ShoreOfAshes.Core
{
    public static class ShaderIDs
    {
        public static readonly int Cells           = Shader.PropertyToID("_Cells");
        public static readonly int ChunkWake       = Shader.PropertyToID("_ChunkWake");
        public static readonly int ChunkActivity   = Shader.PropertyToID("_ChunkActivity");
        public static readonly int ChunkOccupancy  = Shader.PropertyToID("_ChunkOccupancy");
        public static readonly int ActiveChunks    = Shader.PropertyToID("_ActiveChunks");
        public static readonly int ActiveChunksRO  = Shader.PropertyToID("_ActiveChunksRO");
        public static readonly int MaterialTable   = Shader.PropertyToID("_MaterialTable");
        public static readonly int ReactionTable   = Shader.PropertyToID("_ReactionTable");
        public static readonly int AmbientTemp     = Shader.PropertyToID("_AmbientTemp");
        public static readonly int Stats           = Shader.PropertyToID("_Stats");
        public static readonly int PickResult      = Shader.PropertyToID("_PickResult");
        public static readonly int PressureIn      = Shader.PropertyToID("_PressureIn");
        public static readonly int PressureOut     = Shader.PropertyToID("_PressureOut");
        public static readonly int PressureStrength = Shader.PropertyToID("_PressureStrength");
        public static readonly int SlopeThreshold   = Shader.PropertyToID("_SlopeThreshold");
        public static readonly int SlopeNoise       = Shader.PropertyToID("_SlopeNoise");
        public static readonly int Solids       = Shader.PropertyToID("_Solids");
        public static readonly int SolidForces  = Shader.PropertyToID("_SolidForces");
        public static readonly int SolidCount   = Shader.PropertyToID("_SolidCount");

        public static readonly int GridSize       = Shader.PropertyToID("_GridSize");
        public static readonly int ChunkCounts    = Shader.PropertyToID("_ChunkCounts");
        public static readonly int PhaseOffset    = Shader.PropertyToID("_PhaseOffset");
        public static readonly int BlockOffsets   = Shader.PropertyToID("_BlockOffsets");
        public static readonly int UpAxis         = Shader.PropertyToID("_UpAxis");
        public static readonly int Frame          = Shader.PropertyToID("_Frame");
        public static readonly int FlowSalt       = Shader.PropertyToID("_FlowSalt");
        public static readonly int Seed           = Shader.PropertyToID("_Seed");
        public static readonly int Wind           = Shader.PropertyToID("_Wind");
        public static readonly int WakeFrames     = Shader.PropertyToID("_WakeFrames");
        public static readonly int ClearMaterial  = Shader.PropertyToID("_ClearMaterial");
        public static readonly int FloorThickness = Shader.PropertyToID("_FloorThickness");

        public static readonly int BrushCenter   = Shader.PropertyToID("_BrushCenter");
        public static readonly int BrushOrigin   = Shader.PropertyToID("_BrushOrigin");
        public static readonly int CensusZ       = Shader.PropertyToID("_CensusZ");
        public static readonly int BrushFrom     = Shader.PropertyToID("_BrushFrom");
        public static readonly int BrushTo       = Shader.PropertyToID("_BrushTo");
        public static readonly int BrushRadius   = Shader.PropertyToID("_BrushRadius");
        public static readonly int BrushMaterial = Shader.PropertyToID("_BrushMaterial");
        public static readonly int BrushDensity  = Shader.PropertyToID("_BrushDensity");
        public static readonly int RayOrigin     = Shader.PropertyToID("_RayOrigin");
        public static readonly int RayDir        = Shader.PropertyToID("_RayDir");

        public static readonly int ColorTarget = Shader.PropertyToID("_ColorTarget");
        public static readonly int ScreenSize  = Shader.PropertyToID("_ScreenSize");
        public static readonly int CamPos      = Shader.PropertyToID("_CamPos");
        public static readonly int CamForward  = Shader.PropertyToID("_CamForward");
        public static readonly int CamRight    = Shader.PropertyToID("_CamRight");
        public static readonly int CamUp       = Shader.PropertyToID("_CamUp");
        public static readonly int LightDir    = Shader.PropertyToID("_LightDir");
        public static readonly int Shadows     = Shader.PropertyToID("_Shadows");
        public static readonly int FlipY       = Shader.PropertyToID("_FlipY");
        public static readonly int ShowOverlay  = Shader.PropertyToID("_ShowOverlay");
        public static readonly int CursorPos    = Shader.PropertyToID("_CursorPos");
        public static readonly int CursorRadius = Shader.PropertyToID("_CursorRadius");
        public static readonly int CursorActive = Shader.PropertyToID("_CursorActive");

        public static readonly int ViewCenter   = Shader.PropertyToID("_ViewCenter");
        public static readonly int ViewScale    = Shader.PropertyToID("_ViewScale");
        public static readonly int ViewZoom     = Shader.PropertyToID("_ViewZoom");
        public static readonly int CursorCell   = Shader.PropertyToID("_CursorCell");
        public static readonly int CursorColor  = Shader.PropertyToID("_CursorColor");

        public static readonly int Source         = Shader.PropertyToID("_Source");
        public static readonly int Destination    = Shader.PropertyToID("_Destination");
        public static readonly int BloomTex       = Shader.PropertyToID("_BloomTex");
        public static readonly int SrcSize        = Shader.PropertyToID("_SrcSize");
        public static readonly int DstSize        = Shader.PropertyToID("_DstSize");
        public static readonly int BloomThreshold = Shader.PropertyToID("_BloomThreshold");
        public static readonly int BloomIntensity = Shader.PropertyToID("_BloomIntensity");
        public static readonly int HeatHaze       = Shader.PropertyToID("_HeatHaze");
        public static readonly int Grain          = Shader.PropertyToID("_Grain");
        public static readonly int Vignette       = Shader.PropertyToID("_Vignette");
        public static readonly int Time           = Shader.PropertyToID("_SimTime");
    }
}

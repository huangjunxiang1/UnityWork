#ifndef UNITYWORK_SURVEY_TERRAIN_INCLUDED
#define UNITYWORK_SURVEY_TERRAIN_INCLUDED

float SurveyStreamDistance(float2 p)
{
    return abs(p.x + 5.7 - 2.6*sin(p.y*.22) - .9*sin(p.y*.59));
}

#endif
